using Aura.Presence.Sdk;

namespace Aura.Presence.Aion2;

public sealed class Aion2Plugin : IPresencePlugin
{
    public const string IconUrl = "https://cdn.discordapp.com/app-icons/1445982809792708628/20909a4f3c9c35966ddcabd460e00427.png?size=512";
    public const string NpcapUrl = "https://npcap.com/#download";

    private const string ProcessName = "AION2";
    private const string FindSetting = "findCharacter";
    private const string CharacterSetting = "character";
    private const string PageButtonSetting = "pageButton";
    private const string ActiveSetting = "activeCharacter";
    private const string CharacterCard = "Your character";

    private static readonly TimeSpan PollInterval = TimeSpan.FromSeconds(2);
    private static readonly TimeSpan LogGrace = TimeSpan.FromMinutes(1);
    private static readonly TimeSpan LookupInterval = TimeSpan.FromMinutes(10);
    private static readonly TimeSpan EnterGrace = TimeSpan.FromSeconds(5);
    private static readonly TimeSpan LookupRetry = TimeSpan.FromMinutes(1);

    private readonly Aion2Site _site = new();
    private readonly object _gate = new();
    private readonly Dictionary<int, string> _dungeons = [];
    private bool _learnedOldLogs;

    private IPluginContext _context = null!;
    private CancellationTokenSource? _lifetime;
    private Task? _loop;
    private string _name = "";
    private bool _pageButton;
    private Aion2Capture? _capture;
    private bool _findCharacter;
    private int? _capturePid;
    private CancellationTokenSource? _captureStop;
    private Task? _captureLoop;
    private (Aion2Self Self, DateTimeOffset At)? _playing;
    private Aion2Status _status = new();
    private (Aion2Self Self, DateTimeOffset At)? _savedPlaying;
    private DateTimeOffset? _enteredAt;
    private DateTimeOffset? _seenAt;
    private string? _logPath;
    private (long Length, DateTime At) _logStamp;
    private Aion2Place? _place;
    private Aion2Identity? _wanted;
    private Aion2Match? _match;
    private Aion2Character? _character;
    private string? _lookupProblem;
    private DateTimeOffset _nextLookup;
    private PresenceActivity? _shown;

    public string Id => "aion2";

    public string DisplayName => "AION 2";

    public int DefaultPriority => 100;

    public string Description => "Shows where you are in AION 2, with the character you play. With Npcap installed, Aura finds your character by itself, alts included.";

    public IReadOnlyList<PluginSetting> Settings =>
    [
        new ToggleSetting(FindSetting, "Find my character with Npcap", true,
            "Aura reads AION 2's own network traffic on your PC with Npcap to see which character you play, alts included, and whether you're fighting, flying or in a party, and how many are in it. It only reads, never sends anything to the game, and keeps only your last character's name, server, class and level.")
            { Card = CharacterCard },
        new LinkSetting("Npcap", _ => new Uri(NpcapUrl), "Get Npcap",
            "Install it with the default options; Aura notices it by itself. Leave \"Restrict Npcap driver's access to Administrators only\" unticked.")
            { Card = CharacterCard, ShowWhen = settings => settings.Get(FindSetting, true) && !File.Exists(Aion2Capture.LibraryPath) },
        new TextSetting(CharacterSetting, "Character name", "",
            Help: "Only needed without Npcap. Aura looks the name up on aion2.plaync.com and finds the server and region.")
            { Card = CharacterCard },
        new ToggleSetting(PageButtonSetting, "Character page button", false,
            "Adds a button to your activity that opens your character's page on aion2.plaync.com.")
            { Card = CharacterCard }
    ];

    public Task StartAsync(IPluginContext context, CancellationToken cancellationToken)
    {
        _context = context;
        _name = context.Settings.Get(CharacterSetting, "").Trim();
        _pageButton = context.Settings.Get(PageButtonSetting, false);

        _findCharacter = context.Settings.Get(FindSetting, true);

        _lifetime = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        _loop = Task.Run(() => RunAsync(_lifetime.Token), CancellationToken.None);

        return Task.CompletedTask;
    }

    public async Task StopAsync(CancellationToken cancellationToken)
    {
        if (_lifetime is not null)
            await _lifetime.CancelAsync();

        if (_loop is not null)
            await _loop.WaitAsync(cancellationToken);

        await StopCaptureAsync();
        _site.Dispose();
        _lifetime?.Dispose();
    }

    public static PresenceActivity Card(Aion2Place place, Aion2Character? character, bool pageButton,
        IReadOnlyDictionary<int, string>? dungeons = null, string? status = null, PresenceParty? party = null)
    {
        status ??= party is null ? null : party.Max > Aion2Status.PartySize ? "In Force" : "In Party";
        var where = place.Phase switch
        {
            Aion2Phase.Lobby => "Choosing a Character",
            Aion2Phase.InGame when status is not null => $"{Aion2Log.Where(place.MapId, dungeons)} - {status}",
            Aion2Phase.InGame => Aion2Log.Where(place.MapId, dungeons),
            _ => "Logging In"
        };
        var playing = place.Phase == Aion2Phase.InGame ? character : null;

        return new PresenceActivity
        {
            Kind = ActivityKind.Playing,
            Name = "AION 2",
            Details = playing is null ? where : $"{playing.Name} - Level {playing.Level} {playing.ClassName}".TrimEnd(),
            State = playing is null ? null : where,
            LargeImage = new PresenceImage(IconUrl, "AION 2"),
            SmallImage = playing?.ClassIconUrl is { } icon
                ? new PresenceImage(icon, playing.ServerName.Length > 0 ? $"{playing.ClassName} - {playing.ServerName}" : playing.ClassName)
                : null,
            StartedAt = place.Since,
            Party = place.Phase == Aion2Phase.InGame ? party : null,
            Buttons = pageButton && character?.Page is { } page ? [new PresenceButton("Character Page", page)] : []
        };
    }

    private async Task RunAsync(CancellationToken token)
    {
        while (!token.IsCancellationRequested)
        {
            try
            {
                await PollAsync(token);
            }
            catch (OperationCanceledException) when (token.IsCancellationRequested)
            {
                return;
            }
            catch (Exception exception)
            {
                _context.Log.Warn("Reading AION 2 failed.", exception);
                _context.ReportHealth(PluginHealth.Degraded, "Couldn't read AION 2; check the log.");
            }

            try
            {
                await Task.Delay(PollInterval, token);
            }
            catch (OperationCanceledException)
            {
                return;
            }
        }
    }

    private async Task PollAsync(CancellationToken token)
    {
        var (startedAt, processId) = Game();

        if (_findCharacter)
            _capture ??= Aion2Capture.Load();

        var captureProblem = !_findCharacter ? null : _capture is null ? "Install Npcap so Aura can find your character." : _capture.Problem;

        if (processId == 0)
        {
            _context.ReportHealth(PluginHealth.Waiting, $"AION 2 isn't running. {captureProblem}".TrimEnd());
            _logPath = null;
            _place = null;
            _enteredAt = null;
            _seenAt = null;
            await StopCaptureAsync();
            await ShowAsync(null);
            return;
        }

        var now = DateTimeOffset.UtcNow;
        _seenAt ??= startedAt == DateTimeOffset.MinValue ? now : startedAt;
        ReadLog(startedAt);
        StartCapture(processId, startedAt);
        var self = Playing($"{processId}:{startedAt.UtcTicks}");
        var wanted = self is not null ? new Aion2Identity(self.Name, self) : _name.Length > 0 ? new Aion2Identity(_name, null) : null;

        if (wanted != _wanted)
        {
            _context.Log.Info(wanted is null ? "No character to show." :
                $"Showing the character '{wanted.Name}'{(wanted.Self is null ? " from the settings" : " found in the game's traffic")}.");
            _wanted = wanted;
            _match = null;
            _character = null;
            _lookupProblem = null;
            _nextLookup = now;
        }

        if (_wanted is not null && now >= _nextLookup)
            await LookUpAsync(_wanted, now, token);

        var noLog = _logPath is null && now - _seenAt > LogGrace;
        _context.ReportHealth(noLog || _lookupProblem is not null ? PluginHealth.Degraded : PluginHealth.Healthy,
            noLog ? "Couldn't find AION 2's log, so only the game is shown; check the log."
            : _lookupProblem ?? (_wanted is not null ? "Showing AION 2."
                : captureProblem is not null ? $"Showing AION 2. {captureProblem}"
                : _capture is not null && _place?.Phase == Aion2Phase.InGame ? "Showing AION 2. Your character appears after your next teleport."
                : "Showing AION 2."));
        string? status;
        PresenceParty? party;

        lock (_gate)
        {
            status = _status.Text(now);
            party = _status.Party;
        }

        await ShowAsync(Card(_place ?? new Aion2Place(Aion2Phase.Starting, null, _seenAt.Value), Aion2Character.Playing(self, _character), _pageButton, _dungeons, status, party));
    }

    public static string Saved(string game, Aion2Self self, DateTimeOffset at) =>
        $"{game}:{at.UtcTicks}:{self.ServerId}:{self.ClassId}:{self.Level}:{self.Name}";

    public static (Aion2Self Self, DateTimeOffset At)? Restored(string game, string saved) =>
        saved.StartsWith($"{game}:", StringComparison.Ordinal) && saved[(game.Length + 1)..].Split(':') is [var at, var server, var classId, var level, var name] &&
        long.TryParse(at, out var ticks) && int.TryParse(server, out var serverId) && int.TryParse(classId, out var knownClass) &&
        int.TryParse(level, out var knownLevel)
            ? (new Aion2Self(name, serverId, knownClass, knownLevel), new DateTimeOffset(ticks, TimeSpan.Zero))
            : null;

    private Aion2Self? Playing(string game)
    {
        (Aion2Self Self, DateTimeOffset At)? playing;

        lock (_gate)
            playing = _playing;

        if (playing is not { } known || _enteredAt - known.At > EnterGrace)
            return null;

        if (playing != _savedPlaying)
        {
            _savedPlaying = playing;
            _context.Settings.Set(ActiveSetting, Saved(game, known.Self, known.At));
        }

        return known.Self;
    }

    private void StartCapture(int processId, DateTimeOffset startedAt)
    {
        if (_capture is not { } capture || _capturePid == processId)
            return;

        if (Restored($"{processId}:{startedAt.UtcTicks}", _context.Settings.Get(ActiveSetting, "")) is { } restored)
        {
            lock (_gate)
            {
                _playing = restored;
                _status.Entered(restored.Self.Name);
            }

            _savedPlaying = restored;
        }

        _captureStop?.Cancel();
        _capturePid = processId;
        _captureStop = CancellationTokenSource.CreateLinkedTokenSource(_lifetime!.Token);
        var token = _captureStop.Token;
        var streams = new Dictionary<int, Aion2Stream>();
        _context.Log.Info("Reading AION 2's traffic with Npcap to find the character you play.");

        _captureLoop = Task.Factory.StartNew(() =>
        {
            try
            {
                capture.Run(ProcessName, (port, sequence, payload) => Received(streams, port, sequence, payload.Span),
                    note => _context.Log.Debug(note), token);
            }
            catch (Exception exception)
            {
                _context.Log.Warn("Reading AION 2's traffic stopped.", exception);
            }
        }, CancellationToken.None, TaskCreationOptions.LongRunning, TaskScheduler.Default);
    }

    private void Received(Dictionary<int, Aion2Stream> streams, int port, uint sequence, ReadOnlySpan<byte> payload)
    {
        if (!streams.TryGetValue(port, out var stream))
            streams[port] = stream = new Aion2Stream();

        foreach (var packet in stream.Feed(sequence, payload))
        {
            var self = Aion2Stream.Self(packet);
            var now = DateTimeOffset.UtcNow;

            lock (_gate)
            {
                if (self is null)
                {
                    _status.Read(packet, now);
                    continue;
                }

                _playing = (self, now);
                _status.Entered(self.Name);
            }
        }
    }

    private async Task StopCaptureAsync()
    {
        if (_captureStop is null)
            return;

        await _captureStop.CancelAsync();

        if (_captureLoop is not null)
            await _captureLoop.WaitAsync(TimeSpan.FromSeconds(2)).ContinueWith(_ => { }, TaskScheduler.Default);

        _captureStop.Dispose();
        _captureStop = null;
        _captureLoop = null;
        _capturePid = null;
        _savedPlaying = null;

        lock (_gate)
        {
            _playing = null;
            _status = new Aion2Status();
        }
    }

    private void ReadLog(DateTimeOffset startedAt)
    {
        if (Aion2Log.Newest(Aion2Log.Folder, startedAt.UtcDateTime) is not { } path)
            return;

        var file = new FileInfo(path);
        var stamp = (file.Length, file.LastWriteTimeUtc);

        if (path == _logPath && stamp == _logStamp)
            return;

        if (path != _logPath)
            _context.Log.Info($"Reading AION 2's log {file.Name}.");

        if (!_learnedOldLogs)
        {
            _learnedOldLogs = true;

            foreach (var old in Directory.EnumerateFiles(Aion2Log.Folder, "*.breadcrumb.log"))
                Aion2Log.LearnDungeons(Aion2Log.ReadLines(old), _dungeons);

            _context.Log.Info($"Learned the names of {_dungeons.Count} dungeons from AION 2's logs.");
        }

        _logPath = path;
        _logStamp = stamp;
        var lines = Aion2Log.ReadLines(path);
        var place = Aion2Log.Read(lines);
        _enteredAt = Aion2Log.Entered(lines);
        Aion2Log.LearnDungeons(lines, _dungeons);

        if (place is not null && (place.Phase != _place?.Phase || place.MapId != _place.MapId))
            _context.Log.Info($"{place.Phase}{(place.MapId is { } map ? $" on map {map} ({Aion2Log.Where(map, _dungeons)})" : "")}.");

        _place = place;
    }

    private async Task LookUpAsync(Aion2Identity wanted, DateTimeOffset now, CancellationToken token)
    {
        try
        {
            if (_match is null)
            {
                var found = await _site.SearchAsync(wanted.Name, token);
                _match = Aion2Site.Pick(wanted.Name, found, wanted.Self, Aion2Site.CachedPortraits());
                var named = found.Count(match => match.Name.Equals(wanted.Name, StringComparison.OrdinalIgnoreCase));

                _context.Log.Info(_match is null
                    ? $"Found {named} characters named '{wanted.Name}' on aion2.plaync.com, and none is yours."
                    : $"Found '{_match.Name}' on server {_match.ServerId} ({_match.Region}).");

                _lookupProblem = _match is not null || wanted.Self is not null ? null
                    : named == 0 ? $"Couldn't find a character named {wanted.Name} on aion2.plaync.com; check the name."
                    : $"Several characters are named {wanted.Name}, and Aura couldn't tell which is yours.";
            }

            if (_match is not null)
            {
                _character = await _site.CharacterAsync(_match, token);
                _lookupProblem = _character is null ? "Couldn't read your character's page on aion2.plaync.com; check the log." : null;

                if (_character is null)
                {
                    _context.Log.Warn($"The character page of '{_match.Name}' had no profile; searching again next time.");
                    _match = null;
                }
            }

            _nextLookup = now + LookupInterval;
        }
        catch (Exception exception) when (exception is HttpRequestException or TaskCanceledException && !token.IsCancellationRequested)
        {
            _context.Log.Warn("Looking up the character on aion2.plaync.com failed.", exception);
            _lookupProblem ??= "Couldn't reach aion2.plaync.com; trying again.";
            _nextLookup = now + LookupRetry;
        }
    }

    private async Task ShowAsync(PresenceActivity? activity)
    {
        if (activity == _shown || (activity is not null && _shown is not null &&
                                   activity with { Buttons = _shown.Buttons } == _shown && activity.Buttons.SequenceEqual(_shown.Buttons)))
            return;

        _shown = activity;

        if (activity is null)
            await _context.Activity.ClearAsync();
        else
            await _context.Activity.ReportAsync(activity);
    }

    private static (DateTimeOffset StartedAt, int ProcessId) Game()
    {
        (DateTimeOffset, int) game = default;

        foreach (var process in System.Diagnostics.Process.GetProcessesByName(ProcessName))
        {
            using (process)
            {
                DateTimeOffset started;

                try
                {
                    started = new DateTimeOffset(process.StartTime.ToUniversalTime(), TimeSpan.Zero);
                }
                catch (Exception exception) when (exception is InvalidOperationException or System.ComponentModel.Win32Exception)
                {
                    started = DateTimeOffset.MinValue;
                }

                if (game.Item2 == 0 || started < game.Item1)
                    game = (started, process.Id);
            }
        }

        return game;
    }
}
