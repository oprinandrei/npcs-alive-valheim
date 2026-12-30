namespace NpcsAlive.Npc
{
    /// <summary>What the manager, stats and debug camera need from any NPC role (gatherer, builder, ...).</summary>
    internal interface INpcRole
    {
        INpcBody Body { get; }
        ZDOID Id { get; }
        string Name { get; }
        /// <summary>"gatherer", "builder"; saved as na_role.</summary>
        string Role { get; }
        /// <summary>What it is doing now, for stats and the debug camera.</summary>
        string JobText { get; }
        int CarriedCount { get; }

        /// <summary>Runs in place of the creature's AI on every fixed update.</summary>
        void FixedTick(float dt);
    }
}
