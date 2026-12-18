// Usage: TomeHarness [export|live] [sqpack dir]   (or set FFXIV_SQPACK). Exits 1 if any check fails.
using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using Lumina;
using Lumina.Excel;
using TomeMammet;

var mode = args.FirstOrDefault() ?? "test";
var sqpack = args.Length > 1 ? args[1]
    : Environment.GetEnvironmentVariable("FFXIV_SQPACK") ?? @"C:\Program Files (x86)\SquareEnix\FINAL FANTASY XIV - A Realm Reborn\game\sqpack";
var snapPath = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", "snapshot", "gear.json"));

GearData LoadLive()
{
    var sw = Stopwatch.StartNew();
    var d = GearLoader.Load(new LuminaSheets(new GameData(sqpack)));
    Console.WriteLine($"   loaded from game {d.Patch} in {sw.Elapsed.TotalSeconds:0.0}s: {d.Offers.Count} offers, {d.Items.Count} items, {d.Jobs.Count} jobs");
    return d;
}

if (mode == "export")
{
    var d = LoadLive();
    Snapshot.Save(d, snapPath);
    Console.WriteLine($"   saved {snapPath} ({new FileInfo(snapPath).Length / 1024} KB)");
    return 0;
}
if (mode == "dump")
{
    var d = LoadLive();
    foreach (var b in GearData.Bands)
        foreach (var (o, i) in d.OffersAt(b).OrderBy(x => x.Item.Slot).ThenBy(x => x.Item.ILvl))
            Console.WriteLine($"{b} {i.ILvl} {i.Slot,-8} {d.GroupLabel(i),-10} {o.Cost,4} {i.Id,6} {i.Name} | {o.Vendor} @ {o.Place} | {o.ShopName}");
    return 0;
}

var data = mode == "live" ? LoadLive() : Snapshot.Load(snapPath);
return Tests.Run(data, mode == "live");

sealed class LuminaSheets(GameData gd) : ISheets
{
    public ExcelSheet<T> Sheet<T>() where T : struct, IExcelRow<T> => gd.GetExcelSheet<T>()!;
    public SubrowExcelSheet<T> Subrows<T>() where T : struct, IExcelSubrow<T> => gd.GetSubrowExcelSheet<T>()!;
    public ExcelSheet<RawRow> Raw(string name) => gd.Excel.GetSheet<RawRow>(name: name);
    public T? File<T>(string path) where T : Lumina.Data.FileResource => gd.GetFile<T>(path);
    public string Version => gd.Repositories.TryGetValue("ffxiv", out var r) ? r.Version : "";
}
