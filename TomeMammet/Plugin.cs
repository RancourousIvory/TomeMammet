using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Dalamud.Game.Command;
using Dalamud.Interface.Windowing;
using Dalamud.IoC;
using Dalamud.Plugin;
using Dalamud.Plugin.Services;

namespace TomeMammet;

public sealed unsafe class Plugin : IDalamudPlugin
{
    [PluginService] internal static IDalamudPluginInterface PluginInterface { get; private set; } = null!;
    [PluginService] internal static ICommandManager CommandManager { get; private set; } = null!;
    [PluginService] internal static IClientState ClientState { get; private set; } = null!;
    [PluginService] internal static IPlayerState PlayerState { get; private set; } = null!;
    [PluginService] internal static IFramework Framework { get; private set; } = null!;
    [PluginService] internal static IPluginLog Log { get; private set; } = null!;
    [PluginService] internal static IDataManager DataManager { get; private set; } = null!;
    [PluginService] internal static IGameInventory GameInventory { get; private set; } = null!;
    [PluginService] internal static IChatGui Chat { get; private set; } = null!;

    private const string Command = "/tomemammet";
    private static readonly TimeSpan Debounce = TimeSpan.FromMilliseconds(500);
    private static readonly TimeSpan Fallback = TimeSpan.FromSeconds(30);
    private static readonly TimeSpan AllaganStale = TimeSpan.FromMinutes(2);
    private static readonly TimeSpan AllaganRetry = TimeSpan.FromSeconds(10);

    public Configuration Config { get; }
    public GearData? Data { get; private set; }
    public string LoadError { get; private set; } = "";
    public Ownership? Owner { get; private set; }

    public Plan Plan { get; private set; } = new();
    public List<Owned> Owned { get; private set; } = new();
    public Dictionary<uint, int> Levels { get; private set; } = new();
    public int Poetics { get; private set; }

    /// <summary>Levels, gear and plan belong to the character that's logged in. False until the first read after a login.</summary>
    public bool Ready { get; private set; }

    /// <summary>The leveling earring is equipped, in the armoury, bags, saddlebag or on a retainer.</summary>
    public bool HasLevelingEarring => Owned.Any(o => o.ItemId == GearData.LevelingEarringId);

    public Dictionary<Slot, (int Free, int Size)> Armoury { get; private set; } = new();

    private readonly WindowSystem windows = new("TomeMammet");
    private readonly MainWindow mainWindow;
    private DateTime? pendingSince = DateTime.MinValue;
    private DateTime lastRead = DateTime.MinValue;
    private bool readFailed;
    private bool wasOpen;
    private ulong characterId;
    private volatile bool disposed;

    public Plugin()
    {
        Config = PluginInterface.GetPluginConfig() as Configuration ?? new Configuration();
        mainWindow = new MainWindow(this);
        windows.AddWindow(mainWindow);

        // Reading the sheets takes a second or two: do it off the game thread.
        Task.Run(() =>
        {
            try
            {
                var d = GearLoader.Load(new DalamudSheets(DataManager));
                if (disposed)
                    return;
                Framework.RunOnFrameworkThread(() =>
                {
                    if (disposed)
                        return;
                    foreach (var p in d.Problems)
                        Log.Warning($"Tome Mammet: {p}");
                    Owner = new Ownership(d, Config);
                    Data = d;
                    Request();
                });
            }
            catch (Exception e)
            {
                if (disposed)
                    return;
                LoadError = e.Message;
                Log.Error(e, "Tome Mammet: couldn't read the game data");
            }
        });

        CommandManager.AddHandler(Command, new CommandInfo(OnCommand)
        {
            HelpMessage = "Open Tome Mammet. \"/tomemammet recommend <job> <level>\" lists what Recommend Gear should pick once the plan is bought.",
        });
        PluginInterface.UiBuilder.Draw += windows.Draw;
        PluginInterface.UiBuilder.OpenMainUi += OpenWindow;
        PluginInterface.UiBuilder.OpenConfigUi += OpenWindow;
        Framework.Update += OnUpdate;
        ClientState.Login += Request;
        ClientState.Logout += OnLogout;
        ClientState.LevelChanged += OnLevelChanged;
        GameInventory.InventoryChanged += OnInventoryChanged;
    }

    public void Dispose()
    {
        disposed = true;
        GameInventory.InventoryChanged -= OnInventoryChanged;
        ClientState.LevelChanged -= OnLevelChanged;
        ClientState.Login -= Request;
        ClientState.Logout -= OnLogout;
        Framework.Update -= OnUpdate;
        PluginInterface.UiBuilder.Draw -= windows.Draw;
        PluginInterface.UiBuilder.OpenMainUi -= OpenWindow;
        PluginInterface.UiBuilder.OpenConfigUi -= OpenWindow;
        CommandManager.RemoveHandler(Command);
        windows.RemoveAllWindows();
        Config.Save();
    }

    private void OpenWindow() => mainWindow.IsOpen = true;

    private void OnLogout(int type, int code) => Forget();

    /// <summary>Drop everything that belongs to the character that just left.</summary>
    private void Forget()
    {
        Ready = false;
        characterId = 0;
        Levels = new Dictionary<uint, int>();
        Owned = new List<Owned>();
        Armoury = new Dictionary<Slot, (int Free, int Size)>();
        Plan = new Plan();
        Poetics = 0;
        Owner?.Reset();
    }

    /// <summary>The logged-in character's remembered state. Only ask once the game has loaded the character.</summary>
    private CharacterData Character
    {
        get
        {
            var id = PlayerState.ContentId;
            if (!Config.Characters.TryGetValue(id, out var c))
                Config.Characters[id] = c = new CharacterData();
            return c;
        }
    }

    public void Request() => pendingSince ??= DateTime.UtcNow;
    private void OnLevelChanged(uint classJobId, uint level) => Request();
    private void OnInventoryChanged(IReadOnlyCollection<Dalamud.Game.Inventory.InventoryEventArgTypes.InventoryEventArgs> events) => Request();

    /// <summary>Jobs marked leveling. Filled in by <see cref="Refresh"/> the first time: every unlocked job below the cap (limited jobs left out).</summary>
    public HashSet<uint> Leveling
    {
        get => Ready ? Character.Leveling ?? new HashSet<uint>() : new HashSet<uint>();
    }

    private void OnUpdate(IFramework framework)
    {
        if (!CharacterLoaded || Data == null || Owner == null)
            return;
        var now = DateTime.UtcNow;
        var open = mainWindow.IsOpen;
        var opened = open && !wasOpen;
        wasOpen = open;

        // Allagan Tools: on window open, every 2 minutes while open, every 10 seconds until it answers.
        if (open && Config.UseAllaganTools && Ready && (opened || AllaganIsStale) && now - Owner.LastAskUtc > AllaganRetry && Owner.AskAllagan())
            Request();

        var due = pendingSince is { } since && now - since >= Debounce
                  || open && (!Ready || now - lastRead >= Fallback) && now - lastRead >= Debounce
                  || opened;
        if (!due)
            return;
        lastRead = now;
        pendingSince = null;
        try
        {
            // Nobody is looking: only note down an open saddlebag or retainer. Opening the window plans again.
            if (open)
                Refresh();
            else
                Owner.Remember(Character);
            readFailed = false;
        }
        catch (Exception e)
        {
            if (!readFailed)
                Log.Error(e, "Tome Mammet: failed to read character state");
            readFailed = true;
        }
    }

    private static bool CharacterLoaded => ClientState.IsLoggedIn && PlayerState.IsLoaded && PlayerState.ContentId != 0;

    private bool AllaganIsStale => Owner?.AllaganDoneUtc is not { } done || DateTime.UtcNow - done > AllaganStale;

    /// <summary>Re-read levels, gear and Poetics, and re-plan. Game thread only. Does nothing while the character isn't loaded.</summary>
    public void Refresh()
    {
        if (Data == null || Owner == null || !CharacterLoaded)
            return;
        var ps = FFXIVClientStructs.FFXIV.Client.Game.UI.PlayerState.Instance();
        if (ps == null)
            return;
        var levels = new Dictionary<uint, int>();
        foreach (var j in Data.Jobs)
            if (j.ExpIndex >= 0 && j.ExpIndex < ps->ClassJobLevels.Length)
                levels[j.Id] = Math.Max(0, (int)ps->ClassJobLevels[j.ExpIndex]);
        if (levels.Values.All(l => l == 0))
            return; // every character has a combat class: the levels aren't in yet
        if (characterId != PlayerState.ContentId)
        {
            Forget();
            characterId = PlayerState.ContentId;
        }
        var mem = Character;
        if (mem.Leveling == null)
        {
            mem.Leveling = Data.Jobs.Where(j => !j.Limited && levels.GetValueOrDefault(j.Id) is > 0 and < 100).Select(j => j.Id).ToHashSet();
            Config.Save();
        }
        Levels = levels;
        Owned = Owner.Read(mem);
        Poetics = Ownership.Poetics(Data.PoeticsItemId);
        Armoury = Ownership.ArmouryFree();
        Plan = Planner.Make(Data, Levels, mem.Leveling, Owned, Config.Plan);
        Ready = true;
    }

    private void OnCommand(string command, string args)
    {
        var parts = args.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length == 0)
        {
            mainWindow.Toggle();
            return;
        }
        if (parts[0].Equals("recommend", StringComparison.OrdinalIgnoreCase) && parts.Length >= 3)
        {
            if (Data == null || Owner == null)
            {
                Chat.PrintError(LoadError.Length > 0 ? "Tome Mammet: couldn't read the game data: " + LoadError : "Tome Mammet: still reading the Poetics shops, try again in a moment.");
                return;
            }
            if (!CharacterLoaded)
            {
                Chat.PrintError("Tome Mammet: log in to a character first.");
                return;
            }
            var job = Data.Job(parts[1]);
            if (job == null || !int.TryParse(parts[2], out var level) || level is < 1 or > 100)
            {
                Chat.PrintError("Tome Mammet: usage /tomemammet recommend <job abbreviation> <level>, e.g. /tomemammet recommend PLD 90");
                return;
            }
            Refresh();
            if (Ready && Config.UseAllaganTools && AllaganIsStale && Owner.AskAllagan())
                Refresh();
            if (!Ready)
            {
                Chat.PrintError("Tome Mammet: your character is still loading, try again in a moment.");
                return;
            }
            Chat.Print($"Tome Mammet: Recommend Gear for {job.Abbr} at {level}, once the queue is bought:");
            foreach (var line in RecommendLines(job, level))
                Chat.Print("  " + line);
            return;
        }
        Chat.PrintError("Tome Mammet: /tomemammet opens the window; /tomemammet recommend <job> <level> checks the plan against Recommend Gear.");
    }

    public IEnumerable<string> RecommendLines(JobInfo job, int level)
    {
        if (Data == null)
            yield break;
        foreach (var (slot, index, piece, source) in Planner.Recommend(Data, job, level, Owned, Plan))
        {
            if (slot == Slot.OffHand && piece == null)
                continue;
            if (slot == Slot.Ears && !Config.Plan.Earrings)
            {
                yield return HasLevelingEarring
                    ? $"Earrings: {Data.LevelingEarring} (not planned; it scales with your level)"
                    : $"Earrings: not planned, and {Data.LevelingEarring} wasn't found in your gear (tick \"Plan earrings too\" to plan them)";
                continue;
            }
            var name = slot.Name() + (slot == Slot.Ring ? $" {index + 1}" : "");
            yield return piece == null
                ? $"{name}: nothing at Poetics item level (the game will pick something lower)"
                : $"{name}: {piece.Name} (i{piece.ILvl}, {source})";
        }
    }
}
