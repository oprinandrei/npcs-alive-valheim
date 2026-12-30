namespace NpcsAlive.Brain
{
    internal enum BuildJob
    {
        None,
        /// <summary>Walk to the next piece's spot, hammer, place it.</summary>
        Build,
        /// <summary>Walk to a stockpile chest and take materials for the next pieces.</summary>
        Fetch,
        /// <summary>The chests lack what the next piece needs: stay near the stockpile until gatherers bring it.</summary>
        WaitForMaterials,
        /// <summary>Nothing left to build.</summary>
        Idle,
    }

    /// <summary>The builder's choice, free of game types: build when it holds the materials, else fetch, else wait.</summary>
    internal static class BuilderBrain
    {
        public static BuildJob Choose(bool pieceToBuild, bool carryingEnough, bool chestsHaveEnough)
        {
            if (!pieceToBuild)
            {
                return BuildJob.Idle;
            }
            if (carryingEnough)
            {
                return BuildJob.Build;
            }
            return chestsHaveEnough ? BuildJob.Fetch : BuildJob.WaitForMaterials;
        }
    }
}
