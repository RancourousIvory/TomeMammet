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
    public Dictionary<Slot, (int Free, int Size)> Armoury { get; private set; } = new();

    private readonly WindowSystem windows = new("TomeMammet");
    private readonly MainWindow mainWindow;
    private DateTime? pendingSince = DateTime.MinValue;
    private DateTime lastRead = DateTime.MinValue;
    private bool readFailed;
    private bool wasOpen;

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
                foreach (var p in d.Problems)
                    Log.Warning($"Tome Mammet: {p}");
                Owner = new Ownership(d, Config);
                Data = d;
                Request();
            }
            catch (Exception e)
            {
                LoadError = e.Message;
                Log.Error(e, "Tome Mammet: couldn't read the game data");
            }
        });

        CommandManager.AddHandler(Command, new CommandInfo(OnCommand)
        {
            HelpMessage = "Open Tome Mammet. \"/tomemammet recommend <job> <level>\" lists what Recommend Gear should pick once the plan is bought.",
        });
        PluginInterface.UiBuilder.Draw += windows.Draw;
        PluginInterface.UiBuilder.OpenMainUi += mainWindow.Toggle;
        PluginInterface.UiBuilder.OpenConfigUi += mainWindow.Toggle;
        Framework.Update += OnUpdate;
        ClientState.Login += Request;
        ClientState.LevelChanged += OnLevelChanged;
        GameInventory.InventoryChanged += OnInventoryChanged;
    }

    public void Dispose()
    {
        GameInventory.InventoryChanged -= OnInventoryChanged;
        ClientState.LevelChanged -= OnLevelChanged;
        ClientState.Login -= Request;
        Framework.Update -= OnUpdate;
        PluginInterface.UiBuilder.Draw -= windows.Draw;
        PluginInterface.UiBuilder.OpenMainUi -= mainWindow.Toggle;
        PluginInterface.UiBuilder.OpenConfigUi -= mainWindow.Toggle;
        CommandManager.RemoveHandler(Command);
        windows.RemoveAllWindows();
        Config.Save();
    }

    public CharacterData Character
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

    /// <summary>Jobs marked leveling; the first time, every unlocked job below the cap (limited jobs left out).</summary>
    public HashSet<uint> Leveling
    {
        get
        {
            var mem = Character;
            if (mem.Leveling == null && Data != null && Levels.Count > 0)
            {
                mem.Leveling = Data.Jobs.Where(j => !j.Limited && Levels.GetValueOrDefault(j.Id) is > 0 and < 100).Select(j => j.Id).ToHashSet();
                Config.Save();
            }
            return mem.Leveling ?? new HashSet<uint>();
        }
    }

    private void OnUpdate(IFramework framework)
    {
        if (!ClientState.IsLoggedIn || Data == null || Owner == null)
            return;
        var now = DateTime.UtcNow;

        // Allagan Tools: on window open, every 2 minutes while open, every 10 seconds until it answers.
        if (mainWindow.IsOpen && Config.UseAllaganTools)
        {
            var stale = Owner.AllaganDoneUtc is not { } done || now - done > AllaganStale;
            if ((!wasOpen || stale) && now - Owner.LastAskUtc > AllaganRetry && Owner.AskAllagan())
                Request();
        }
        wasOpen = mainWindow.IsOpen;

        var due = pendingSince is { } since && now - since >= Debounce
                  || mainWindow.IsOpen && now - lastRead >= Fallback;
        if (!due)
            return;
        lastRead = now;
        pendingSince = null;
        try
        {
            Refresh();
            readFailed = false;
        }
        catch (Exception e)
        {
            if (!readFailed)
                Log.Error(e, "Tome Mammet: failed to read character state");
            readFailed = true;
        }
    }

    /// <summary>Re-read levels, gear and Poetics, and re-plan. Game thread only.</summary>
    public void Refresh()
    {
        if (Data == null || Owner == null)
            return;
        var ps = FFXIVClientStructs.FFXIV.Client.Game.UI.PlayerState.Instance();
        if (ps == null)
            return;
        var levels = new Dictionary<uint, int>();
        foreach (var j in Data.Jobs)
            if (j.ExpIndex >= 0 && j.ExpIndex < ps->ClassJobLevels.Length)
                levels[j.Id] = Math.Max(0, (int)ps->ClassJobLevels[j.ExpIndex]);
        Levels = levels;
        Owned = Owner.Read(Character);
        Poetics = Ownership.Poetics(Data.PoeticsItemId);
        Armoury = Ownership.ArmouryFree();
        Plan = Planner.Make(Data, Levels, Leveling, Owned, Config.Plan);
    }

    private void OnCommand(string command, string args)
    {
        var parts = args.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length == 0)
        {
            mainWindow.Toggle();
            return;
        }
        if (parts[0].Equals("recommend", StringComparison.OrdinalIgnoreCase) && parts.Length >= 3 && Data != null)
        {
            var job = Data.Job(parts[1]);
            if (job == null || !int.TryParse(parts[2], out var level))
            {
                Chat.PrintError("Tome Mammet: usage /tomemammet recommend <job abbreviation> <level>, e.g. /tomemammet recommend PLD 90");
                return;
            }
            Refresh();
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
                yield return "Earrings: Halone's Earring (not planned; it scales with your level)";
                continue;
            }
            var name = slot.Name() + (slot == Slot.Ring ? $" {index + 1}" : "");
            yield return piece == null
                ? $"{name}: nothing at Poetics item level (the game will pick something lower)"
                : $"{name}: {piece.Name} (i{piece.ILvl}, {source})";
        }
    }
}
