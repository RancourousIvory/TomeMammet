using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface.Windowing;
using RancourousIvory.Theme;

namespace TomeMammet;

/// <summary>Checklist by band and group, the buy queue, jobs and settings, and the Recommend Gear check.</summary>
public sealed class MainWindow : ThemedWindow
{
    private static readonly Vector4 Green = MammetTheme.Good;
    private static readonly Vector4 Amber = MammetTheme.Warn;
    private static readonly Vector4 Grey = MammetTheme.Muted;
    private static readonly Vector4 Blue = MammetTheme.Info;

    private readonly Plugin plugin;
    private int checkJob;
    private int checkBand = 4; // 90

    public MainWindow(Plugin plugin) : base("Tome Mammet###TomeMammetMain")
    {
        this.plugin = plugin;
        SizeConstraints = new WindowSizeConstraints { MinimumSize = new Vector2(560, 320), MaximumSize = new Vector2(2400, 2000) };
        Size = new Vector2(860, 720);
        SizeCondition = ImGuiCond.FirstUseEver;
    }

    private Plan P => plugin.Plan;

    /// <summary>One group's block in the checklist.</summary>
    private sealed record GroupView(string Key, string Label, bool Done, List<PlanRow> Rows);

    /// <summary>One level's block in the checklist.</summary>
    private sealed record BandView(int Band, string Label, List<GroupView> Groups);

    // Text and grouping built from the plan. Rebuilt when the plan or the Poetics count changes, not every frame.
    private Plan? viewPlan;
    private int viewPoetics = -1;
    private string planLine = "", planDetail = "", nextLine = "";
    private bool canBuy;
    private List<BandView> bandViews = new();

    private (Plan Plan, uint Job, int Band)? recommendKey;
    private List<string> recommendLines = new();

    private void UpdateView()
    {
        var poetics = plugin.Poetics;
        if (ReferenceEquals(viewPlan, P) && viewPoetics == poetics)
            return;
        viewPlan = P;
        viewPoetics = poetics;
        var cap = plugin.Data!.PoeticsCap;
        var total = P.TotalCost;
        var trips = (int)Math.Ceiling((double)Math.Max(0, total - poetics) / cap) + (poetics > 0 ? 1 : 0);
        planLine = $"Plan: {P.Queue.Sum(r => r.Quantity)} pieces, {total:N0} Poetics";
        planDetail = $"({string.Join(", ", P.CostByBand.OrderByDescending(kv => kv.Key).Select(kv => $"{kv.Key}: {kv.Value:N0}"))}) · at least {Math.Max(1, trips)} vendor trip(s) at the {cap:N0} cap";
        var next = P.BuyNext(poetics);
        canBuy = next.Count > 0;
        nextLine = canBuy ? string.Join(" · ", next.Select(r => $"{Qty(r)}{r.Item.Name} ({r.TotalCost})")) + $"  — {next.Sum(r => r.TotalCost):N0} total"
            : P.Queue.Count > 0 ? $"Next: {P.Queue[0].Item.Name} needs {P.Queue[0].TotalCost:N0} Poetics ({P.Queue[0].TotalCost - poetics:N0} more)."
            : "";

        bandViews = P.Rows.GroupBy(r => r.Band).OrderByDescending(g => g.Key).Select(b =>
        {
            var buy = b.Where(r => r.State == RowState.Buy).ToList();
            var vendors = string.Join(" / ", b.Select(r => $"{r.Offer.Vendor}, {r.Offer.Place}").Distinct());
            var label = $"Level {b.Key}  —  {(buy.Count == 0 ? "all covered" : $"{buy.Sum(r => r.Quantity)} to buy, {buy.Sum(r => r.TotalCost):N0} Poetics")}  ·  {vendors}###band{b.Key}";
            var groups = b.GroupBy(r => (Kind: r.Item.Slot.IsWeapon() ? 2 : r.Item.Slot.IsAccessory() ? 1 : 0, r.Group))
                .OrderBy(g => g.Key.Kind).ThenBy(g => g.Key.Group)
                .Select(g =>
                {
                    var cost = g.Where(r => r.State == RowState.Buy).Sum(r => r.TotalCost);
                    var kind = g.Key.Kind switch { 0 => "armor", 1 => "accessories", _ => "weapon" };
                    var key = $"{b.Key}{g.Key.Kind}{g.Key.Group}";
                    return new GroupView(key, $"{g.Key.Group} {kind}  ({(cost == 0 ? "done" : $"{cost:N0}")})###{key}", cost == 0, g.ToList());
                }).ToList();
            return new BandView(b.Key, label, groups);
        }).ToList();
    }

    public override void Draw()
    {
        if (plugin.Data == null)
        {
            ImGui.TextColored(Grey, plugin.LoadError.Length > 0 ? "Couldn't read the game data: " + plugin.LoadError : "Reading the Poetics shops…");
            return;
        }
        if (!Plugin.ClientState.IsLoggedIn)
        {
            ImGui.TextColored(Grey, "Log in to a character.");
            return;
        }
        if (!plugin.Ready)
        {
            ImGui.TextColored(Grey, "Reading your character…");
            return;
        }
        UpdateView();
        DrawHeader();
        if (!ImGui.BeginTabBar("tabs"))
            return;
        Tab("Checklist", DrawChecklist);
        Tab("Buy queue", DrawQueue);
        Tab("Jobs & settings", DrawJobs);
        Tab("Check gear", DrawCheck);
        ImGui.EndTabBar();
    }

    private static void Tab(string name, Action draw)
    {
        if (!ImGui.BeginTabItem(name))
            return;
        ImGui.BeginChild("##" + name);
        try
        {
            draw();
        }
        finally
        {
            ImGui.EndChild();
            ImGui.EndTabItem();
        }
    }

    private void DrawHeader()
    {
        ImGui.TextUnformatted($"Poetics: {plugin.Poetics:N0} / {plugin.Data!.PoeticsCap:N0}");
        ImGui.SameLine();
        ImGui.TextColored(Grey, "·");
        ImGui.SameLine();
        if (P.Queue.Count == 0)
            ImGui.TextColored(Green, "Nothing left to buy for the jobs you're leveling.");
        else
        {
            ImGui.TextUnformatted(planLine);
            ImGui.SameLine();
            ImGui.TextColored(Grey, planDetail);
        }

        if (canBuy)
        {
            ImGui.TextColored(Green, $"Buy next with your {plugin.Poetics:N0}:");
            ImGui.SameLine();
            ImGui.TextWrapped(nextLine);
        }
        else if (P.Queue.Count > 0)
            ImGui.TextColored(Amber, nextLine);

        if (plugin.Config.UseAllaganTools && plugin.Owner != null)
            ImGui.TextColored(Grey, plugin.Owner.AllaganStatus);
        ImGui.Separator();
    }

    private static string Qty(PlanRow r) => r.Quantity > 1 ? $"{r.Quantity}× " : "";

    private void DrawChecklist()
    {
        if (ImGui.Checkbox("Hide pieces you already have covered", ref plugin.Config.HideDone))
            plugin.Config.Save();

        foreach (var band in bandViews)
        {
            if (!ImGui.CollapsingHeader(band.Label, band.Band >= 70 ? ImGuiTreeNodeFlags.DefaultOpen : ImGuiTreeNodeFlags.None))
                continue;
            ImGui.Indent();
            foreach (var group in band.Groups)
            {
                if (plugin.Config.HideDone && group.Done)
                    continue;
                if (!ImGui.TreeNodeEx(group.Label, group.Done ? ImGuiTreeNodeFlags.None : ImGuiTreeNodeFlags.DefaultOpen))
                    continue;
                DrawRows(group.Rows);
                ImGui.TreePop();
            }
            ImGui.Unindent();
        }
    }

    private void DrawRows(List<PlanRow> rows)
    {
        if (!ImGui.BeginTable("rows", 5, ImGuiTableFlags.RowBg | ImGuiTableFlags.SizingStretchProp))
            return;
        ImGui.TableSetupColumn("", ImGuiTableColumnFlags.WidthFixed, 22);
        ImGui.TableSetupColumn("Piece", ImGuiTableColumnFlags.WidthStretch, 3);
        ImGui.TableSetupColumn("Cost", ImGuiTableColumnFlags.WidthFixed, 70);
        ImGui.TableSetupColumn("Jobs", ImGuiTableColumnFlags.WidthStretch, 2);
        ImGui.TableSetupColumn("Already covered by", ImGuiTableColumnFlags.WidthStretch, 3);
        foreach (var r in rows)
        {
            if (plugin.Config.HideDone && r.State != RowState.Buy)
                continue;
            ImGui.TableNextRow();
            ImGui.TableNextColumn();
            if (r.State == RowState.Buy)
                ImGui.TextColored(Amber, "[ ]");
            else
                ImGui.TextColored(Green, "[x]");
            ImGui.TableNextColumn();
            ImGui.TextUnformatted($"{r.Item.Slot.Name()}: {Qty(r)}{r.Item.Name}");
            if (ImGui.IsItemHovered())
                ImGui.SetTooltip($"Item level {r.Item.ILvl}, equip level {r.Item.Level}\n{r.Offer.Vendor}, {r.Offer.Place}\nShop: {r.Offer.ShopName}");
            if (r.FarmInstead != null)
            {
                ImGui.SameLine();
                ImGui.TextColored(Blue, "(farm raid instead?)");
                if (ImGui.IsItemHovered())
                    ImGui.SetTooltip($"{r.FarmInstead.Name} (i{r.FarmInstead.ILvl}) is as good and isn't sold for tomestones or crafted: likely a raid or dungeon drop.");
            }
            ImGui.TableNextColumn();
            ImGui.TextUnformatted(r.State == RowState.Buy ? $"{r.TotalCost:N0}" : "—");
            ImGui.TableNextColumn();
            if (r.Needs.Count > 0)
                ImGui.TextWrapped(string.Join(" ", r.Needs.Select(j => j.Abbr)));
            else
                ImGui.TextColored(Grey, r.State == RowState.Owned ? "owned" : "—");
            ImGui.TableNextColumn();
            if (r.CoveredJobs.Count > 0)
            {
                var byPiece = r.CoveredJobs.GroupBy(c => (c.Piece.Id, c.By.Where))
                    .Select(g => $"{string.Join(" ", g.Select(c => c.Job.Abbr))}: {g.First().Piece.Name} (i{g.First().Piece.ILvl}, {g.Key.Where})");
                ImGui.TextColored(Grey, string.Join("\n", byPiece));
            }
        }
        ImGui.EndTable();
    }

    private void DrawQueue()
    {
        if (P.Queue.Count == 0)
        {
            ImGui.TextColored(Green, "Nothing to buy.");
            return;
        }
        ImGui.TextColored(Grey, plugin.Config.Plan.NearestFirst
            ? "Order: what your jobs can wear soonest first; then the most job-levels of use per Poetic."
            : "Order: level 90, then 80, then 70, then 60 and 50; within a level, the most job-levels of use per Poetic first.");
        if (P.EmptyBands.Count > 0)
            ImGui.TextColored(Grey, $"Poetics sells no gear for level {string.Join(", ", P.EmptyBands)} in this patch.");

        if (ImGui.BeginTable("queue", 7, ImGuiTableFlags.RowBg | ImGuiTableFlags.SizingStretchProp | ImGuiTableFlags.Borders))
        {
            ImGui.TableSetupColumn("#", ImGuiTableColumnFlags.WidthFixed, 28);
            ImGui.TableSetupColumn("Lv", ImGuiTableColumnFlags.WidthFixed, 28);
            ImGui.TableSetupColumn("Piece", ImGuiTableColumnFlags.WidthStretch, 3);
            ImGui.TableSetupColumn("Cost", ImGuiTableColumnFlags.WidthFixed, 50);
            ImGui.TableSetupColumn("Running", ImGuiTableColumnFlags.WidthFixed, 60);
            ImGui.TableSetupColumn("For", ImGuiTableColumnFlags.WidthStretch, 2);
            ImGui.TableSetupColumn("Vendor", ImGuiTableColumnFlags.WidthStretch, 2);
            ImGui.TableHeadersRow();
            var running = 0;
            for (var i = 0; i < P.Queue.Count; i++)
            {
                var r = P.Queue[i];
                running += r.TotalCost;
                ImGui.TableNextRow();
                ImGui.TableNextColumn();
                ImGui.TextUnformatted($"{i + 1}");
                ImGui.TableNextColumn();
                ImGui.TextUnformatted($"{r.Band}");
                ImGui.TableNextColumn();
                ImGui.TextUnformatted($"{Qty(r)}{r.Item.Name}");
                if (r.FarmInstead != null)
                {
                    ImGui.SameLine();
                    ImGui.TextColored(Blue, "(farm?)");
                    if (ImGui.IsItemHovered())
                        ImGui.SetTooltip($"{r.FarmInstead.Name} (i{r.FarmInstead.ILvl}) is as good: likely a raid drop.");
                }
                ImGui.TableNextColumn();
                ImGui.TextUnformatted($"{r.TotalCost:N0}");
                ImGui.TableNextColumn();
                ImGui.TextColored(running <= plugin.Poetics ? Green : Grey, $"{running:N0}");
                ImGui.TableNextColumn();
                ImGui.TextWrapped(string.Join(" ", r.Needs.Select(j => j.Abbr)));
                ImGui.TableNextColumn();
                ImGui.TextUnformatted(r.Offer.Vendor);
                if (ImGui.IsItemHovered())
                    ImGui.SetTooltip(r.Offer.Place);
            }
            ImGui.EndTable();
        }

        ImGui.Spacing();
        ImGui.TextUnformatted("Armoury chest space the queue needs:");
        if (ImGui.BeginTable("armoury", 4, ImGuiTableFlags.RowBg | ImGuiTableFlags.SizingFixedFit))
        {
            ImGui.TableSetupColumn("Page");
            ImGui.TableSetupColumn("Adds");
            ImGui.TableSetupColumn("Free now");
            ImGui.TableSetupColumn("");
            ImGui.TableHeadersRow();
            foreach (var (slot, n) in P.ArmouryUse.OrderBy(kv => kv.Key))
            {
                var page = slot == Slot.MainHand ? "Main hand" : slot == Slot.OffHand ? "Off hand" : slot.Name();
                ImGui.TableNextRow();
                ImGui.TableNextColumn();
                ImGui.TextUnformatted(page);
                ImGui.TableNextColumn();
                ImGui.TextUnformatted($"{n}");
                ImGui.TableNextColumn();
                if (plugin.Armoury.TryGetValue(slot, out var a))
                {
                    ImGui.TextUnformatted($"{a.Free} / {a.Size}");
                    ImGui.TableNextColumn();
                    if (n > a.Free)
                        ImGui.TextColored(Amber, $"{n - a.Free} short");
                }
                else
                {
                    ImGui.TextColored(Grey, "?");
                    ImGui.TableNextColumn();
                }
            }
            ImGui.EndTable();
        }
    }

    private void DrawJobs()
    {
        var d = plugin.Data!;
        var s = plugin.Config.Plan;
        var changed = false;
        var weapons = s.Weapons;
        if (ImGui.Checkbox("Plan weapons too", ref weapons)) { s.Weapons = weapons; changed = true; }
        var earrings = s.Earrings;
        if (ImGui.Checkbox($"Plan earrings too (off: {d.LevelingEarring} covers every job while leveling)", ref earrings)) { s.Earrings = earrings; changed = true; }
        if (!s.Earrings && !plugin.HasLevelingEarring)
            ImGui.TextColored(Amber, $"    {d.LevelingEarring} wasn't found in your gear. Tick this if you don't have it.");
        var current = s.CurrentBand;
        if (ImGui.Checkbox("Plan the level a job is already in (a 92 still wears 90 gear)", ref current)) { s.CurrentBand = current; changed = true; }
        var top = s.TopTierOnly;
        if (ImGui.Checkbox("Only the top Poetics tier counts (off: anything at the lowest Poetics item level of that level is enough)", ref top)) { s.TopTierOnly = top; changed = true; }
        var skip = s.SkipFarmable;
        if (ImGui.Checkbox("Leave 50/60 pieces a raid drop matches out of the buy queue", ref skip)) { s.SkipFarmable = skip; changed = true; }
        var nearest = s.NearestFirst;
        if (ImGui.Checkbox("Buy what your jobs can wear soonest first (off: level 90 gear first, then 80, 70, 60 and 50)", ref nearest)) { s.NearestFirst = nearest; changed = true; }
        var at = plugin.Config.UseAllaganTools;
        if (ImGui.Checkbox("Ask Allagan Tools about saddlebags and retainers", ref at)) { plugin.Config.UseAllaganTools = at; changed = true; }
        if (plugin.Config.UseAllaganTools && plugin.Owner is { } o)
        {
            ImGui.SameLine();
            if (ImGui.SmallButton("Ask now") && o.AskAllagan())
                plugin.Request();
        }

        ImGui.Separator();
        var leveling = plugin.Leveling;
        ImGui.TextUnformatted("Jobs you're leveling:");
        ImGui.SameLine();
        if (ImGui.SmallButton("all unlocked below 100"))
        {
            leveling.Clear();
            foreach (var j in d.Jobs.Where(j => !j.Limited && plugin.Levels.GetValueOrDefault(j.Id) is > 0 and < 100))
                leveling.Add(j.Id);
            changed = true;
        }
        ImGui.SameLine();
        if (ImGui.SmallButton("none"))
        {
            leveling.Clear();
            changed = true;
        }

        if (ImGui.BeginTable("jobs", 4, ImGuiTableFlags.RowBg | ImGuiTableFlags.SizingFixedFit))
        {
            ImGui.TableSetupColumn("Leveling");
            ImGui.TableSetupColumn("Job");
            ImGui.TableSetupColumn("Level");
            ImGui.TableSetupColumn("Gear needed at", ImGuiTableColumnFlags.WidthStretch);
            ImGui.TableHeadersRow();
            foreach (var j in d.Jobs.OrderBy(j => j.Role == 1 ? 0 : j.Role == 4 ? 1 : 2).ThenBy(j => j.Id))
            {
                var lv = plugin.Levels.GetValueOrDefault(j.Id);
                ImGui.TableNextRow();
                ImGui.TableNextColumn();
                var on = leveling.Contains(j.Id);
                if (ImGui.Checkbox($"##lv{j.Id}", ref on))
                {
                    if (on) leveling.Add(j.Id); else leveling.Remove(j.Id);
                    changed = true;
                }
                ImGui.TableNextColumn();
                ImGui.TextUnformatted(j.Name + (j.Limited ? " (limited)" : ""));
                ImGui.TableNextColumn();
                ImGui.TextUnformatted(lv > 0 ? $"{lv}" : $"— (starts {j.StartLevel})");
                ImGui.TableNextColumn();
                var bands = GearData.Bands.Where(b => Planner.NeedsBand(j, lv, b, s)).ToList();
                ImGui.TextColored(on ? Vector4.One : Grey, bands.Count == 0 ? "—" : string.Join(", ", bands));
            }
            ImGui.EndTable();
        }

        if (changed)
        {
            plugin.Config.Save();
            plugin.Request();
        }
    }

    private void DrawCheck()
    {
        var d = plugin.Data!;
        ImGui.TextWrapped("What the game's Recommend Gear should equip once the buy queue is bought: per slot, the highest item level piece the job can wear at that level. Buy the pieces, switch to the job at that level, press Recommend Gear in the Character window and compare. Same as /tomemammet recommend <job> <level>.");
        var jobs = d.Jobs.Where(j => !j.Limited).ToList();
        checkJob = Math.Clamp(checkJob, 0, jobs.Count - 1);
        ImGui.SetNextItemWidth(160);
        if (ImGui.BeginCombo("Job", jobs[checkJob].Name))
        {
            for (var i = 0; i < jobs.Count; i++)
                if (ImGui.Selectable(jobs[i].Name, i == checkJob))
                    checkJob = i;
            ImGui.EndCombo();
        }
        ImGui.SameLine();
        ImGui.SetNextItemWidth(90);
        var bandNames = GearData.Bands.Select(b => b.ToString()).ToArray();
        ImGui.Combo("Level", ref checkBand, bandNames, bandNames.Length);
        ImGui.Separator();
        var key = (P, jobs[checkJob].Id, GearData.Bands[checkBand]);
        if (recommendKey != key)
        {
            recommendKey = key;
            recommendLines = plugin.RecommendLines(jobs[checkJob], GearData.Bands[checkBand]).ToList();
        }
        foreach (var line in recommendLines)
            ImGui.TextUnformatted(line);
    }
}
