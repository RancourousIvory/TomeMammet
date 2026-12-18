using System;
using System.Collections.Generic;
using Dalamud.Configuration;

namespace TomeMammet;

[Serializable]
public class Configuration : IPluginConfiguration
{
    public int Version { get; set; } = 1;

    public PlanSettings Plan = new();

    /// <summary>Checklist: hide pieces you already own or don't need.</summary>
    public bool HideDone = false;

    /// <summary>Ask Allagan Tools for saddlebag and retainer contents.</summary>
    public bool UseAllaganTools = true;

    /// <summary>Retainer names by retainer id (the game only lists them after a summoning bell).</summary>
    public Dictionary<ulong, string> RetainerNames = new();

    /// <summary>Remembered state per character, by content id.</summary>
    public Dictionary<ulong, CharacterData> Characters = new();

    public void Save() => Plugin.PluginInterface.SavePluginConfig(this);
}

[Serializable]
public class CharacterData
{
    /// <summary>Jobs marked "leveling". Null until first seen: then every unlocked job below the cap.</summary>
    public HashSet<uint>? Leveling;

    /// <summary>Saddlebag gear as last seen open (the game only loads it while the saddlebag is open).</summary>
    public List<uint> Saddlebag = new();
    public DateTime? SaddlebagSeenUtc;

    /// <summary>Retainer gear as last seen (retainer id → item ids), for when Allagan Tools isn't there.</summary>
    public Dictionary<ulong, List<uint>> Retainers = new();
}
