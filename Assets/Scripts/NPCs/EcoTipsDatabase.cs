using System;
using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// Simple ScriptableObject that stores a list of eco-tips
/// and can return a random or uncollected one.
/// </summary>
[CreateAssetMenu(fileName = "EcoTipsDatabase", menuName = "Game/Eco Tips Database")]
public class EcoTipsDatabase : ScriptableObject
{
    [TextArea(2, 5)]
    [SerializeField] private List<string> tips = new List<string>();

    public IReadOnlyList<string> Tips => tips;

    /// <summary>
    /// Returns a random eco-tip from the list.
    /// If the list is empty, returns an empty string.
    /// </summary>
    public string GetRandomTip()
    {
        if (tips == null || tips.Count == 0)
        {
            return string.Empty;
        }

        int index = UnityEngine.Random.Range(0, tips.Count);
        return tips[index];
    }

    /// <summary>
    /// Prefers returning a random tip that has not yet been collected.
    /// Falls back to GetRandomTip() once all unique tips are collected.
    /// </summary>
    public string GetNextUncollectedTip(Func<string, bool> isCollected)
    {
        if (tips == null || tips.Count == 0)
            return string.Empty;

        if (isCollected != null)
        {
            var candidates = new List<string>();
            for (int i = 0; i < tips.Count; i++)
            {
                string t = tips[i];
                if (!string.IsNullOrWhiteSpace(t) && !isCollected(t))
                    candidates.Add(t);
            }

            if (candidates.Count > 0)
                return candidates[UnityEngine.Random.Range(0, candidates.Count)];
        }

        return GetRandomTip();
    }
}
