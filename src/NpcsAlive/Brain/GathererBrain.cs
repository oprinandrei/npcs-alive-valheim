using System;
using System.Collections.Generic;

namespace NpcsAlive.Brain
{
    /// <summary>What a gatherer can do. The brain picks one; the body side (Npc/Gatherer.cs) carries it out.</summary>
    internal enum Job
    {
        None,
        /// <summary>Carry what is held to the stockpile.</summary>
        Deliver,
        /// <summary>Pick up a loose item in the work area.</summary>
        Pickup,
        /// <summary>Move a loose item lying at the stockpile into a chest.</summary>
        Tidy,
        /// <summary>Take a pickable from the ground: stone, flint, branches.</summary>
        Pick,
        /// <summary>Cut a fallen log into wood.</summary>
        ChopLog,
        /// <summary>Fell a standing tree.</summary>
        Fell,
        /// <summary>Hit a rock for stone.</summary>
        Mine,
        /// <summary>Take what is in a treasure chest of the world.</summary>
        Loot,
        /// <summary>Get better tools or clothes: from a chest, or crafted at a station.</summary>
        Gear,
        /// <summary>A village chore: fuel for a fire, food onto a cooking station, cooked food off it.</summary>
        Chore,
        Wander,
    }

    /// <summary>One thing the gatherer could do next: the closest target of its kind.</summary>
    internal struct Candidate
    {
        public Job Job;
        /// <summary>Item prefab it yields, such as Wood or Stone; scored by how much the village needs it.</summary>
        public string Resource;
        /// <summary>Distance from the gatherer, in metres.</summary>
        public float Distance;
        /// <summary>The caller's index for the target; the brain does not read it.</summary>
        public int Ref;
        /// <summary>The target stands where the village plans to build: worth clearing whatever the stockpile holds.</summary>
        public bool Clearing;
    }

    /// <summary>How much a role likes each job. A role is a set of weights; the brain is the same for all.</summary>
    internal sealed class GathererWeights
    {
        public float Pickup = 1f;
        public float Tidy = 0.6f;
        public float Pick = 0.8f;
        public float ChopLog = 0.9f;
        public float Fell = 0.5f;
        public float Mine = 0.4f;
        public float Loot = 2f;
        public float Deliver = 1f;
        /// <summary>Distance at which a target's score halves, in metres.</summary>
        public float DistanceFalloff = 15f;
        /// <summary>Multiplies the weight of felling or mining a target that stands on a building plot.</summary>
        public float Clearing = 3f;
        /// <summary>Dropped items first, then deliver, then tidy, before any scoring (see ChooseDropsFirst).</summary>
        public bool PrioritizeDrops = true;
    }

    /// <summary>The village's need for a resource, from 0 (has plenty) to 1 (has none).</summary>
    internal interface INeeds
    {
        float Need(string resource);
    }

    /// <summary>
    /// Utility brain for gatherers, free of game types: each candidate gets
    /// weight(job) × need(resource) × distance factor, and the best one wins. Delivering scores by how full the
    /// gatherer is, and always wins when it is full.
    /// </summary>
    internal static class GathererBrain
    {
        /// <summary>Scores below this are not worth walking for; the gatherer delivers or wanders instead.</summary>
        public const float MinScore = 0.02f;

        public static float Score(Candidate c, INeeds needs, GathererWeights w)
        {
            float weight;
            switch (c.Job)
            {
                case Job.Pickup: weight = w.Pickup; break;
                case Job.Tidy: weight = w.Tidy; break;
                case Job.Pick: weight = w.Pick; break;
                case Job.ChopLog: weight = w.ChopLog; break;
                case Job.Fell: weight = w.Fell; break;
                case Job.Mine: weight = w.Mine; break;
                case Job.Loot: weight = w.Loot; break;
                default: return 0f;
            }
            // Tidying does not gather anything new, and nobody knows what is in a chest: need does not change their value.
            float need = c.Job == Job.Tidy || c.Job == Job.Loot || c.Clearing ? 1f : needs.Need(c.Resource);
            if (c.Clearing)
            {
                weight *= w.Clearing;
            }
            float distance = 1f / (1f + Math.Max(0f, c.Distance) / Math.Max(0.1f, w.DistanceFalloff));
            return weight * need * distance;
        }

        /// <summary>
        /// Picks the next job. <paramref name="best"/> is the winning candidate (its Job is Deliver or Wander when
        /// no candidate won), and <paramref name="score"/> its score.
        /// </summary>
        public static Job Choose(IList<Candidate> candidates, int carried, int capacity, INeeds needs, GathererWeights w,
            out Candidate best, out float score)
        {
            best = default;
            score = 0f;
            float fill = capacity > 0 ? (float)carried / capacity : 1f;
            if (carried > 0 && fill >= 1f)
            {
                best.Job = Job.Deliver;
                score = float.MaxValue;
                return Job.Deliver;
            }
            if (w.PrioritizeDrops)
            {
                Job first = ChooseDropsFirst(candidates, carried, needs, w, out best, out score);
                if (first != Job.None)
                {
                    return first;
                }
            }
            for (int i = 0; i < candidates.Count; i++)
            {
                // Tidying needs empty hands: what it picks up goes straight into a chest.
                if (candidates[i].Job == Job.Tidy && carried > 0)
                {
                    continue;
                }
                float s = Score(candidates[i], needs, w);
                if (s > score)
                {
                    score = s;
                    best = candidates[i];
                }
            }
            float deliver = carried > 0 ? w.Deliver * fill : 0f;
            if (carried > 0 && (score < MinScore || deliver > score))
            {
                best = new Candidate { Job = Job.Deliver };
                score = deliver;
                return Job.Deliver;
            }
            if (score < MinScore)
            {
                best = new Candidate { Job = Job.Wander };
                return Job.Wander;
            }
            return best.Job;
        }

        /// <summary>
        /// Fixed order before any scoring: pick up dropped items while any lie in the work area; then take what is
        /// carried to the chests (unless the best next job is picking more off the ground); then move items lying at
        /// the stockpile into a chest. Only then is new wood or stone produced. Returns None when none applies.
        /// </summary>
        private static Job ChooseDropsFirst(IList<Candidate> candidates, int carried, INeeds needs, GathererWeights w,
            out Candidate best, out float score)
        {
            best = default;
            score = 0f;
            if (TryBest(candidates, Job.Pickup, needs, w, ref best, ref score))
            {
                return Job.Pickup;
            }
            if (carried > 0)
            {
                Candidate other = default;
                float otherScore = 0f;
                if (TryBest(candidates, Job.Pick, needs, w, ref other, ref otherScore) && otherScore >= BestOther(candidates, needs, w))
                {
                    best = other;
                    score = otherScore;
                    return Job.Pick;
                }
                best = new Candidate { Job = Job.Deliver };
                score = 1f;
                return Job.Deliver;
            }
            if (TryBest(candidates, Job.Tidy, needs, w, ref best, ref score))
            {
                return Job.Tidy;
            }
            return Job.None;
        }

        private static bool TryBest(IList<Candidate> candidates, Job job, INeeds needs, GathererWeights w, ref Candidate best, ref float score)
        {
            bool any = false;
            for (int i = 0; i < candidates.Count; i++)
            {
                if (candidates[i].Job != job)
                {
                    continue;
                }
                float s = Score(candidates[i], needs, w);
                if (!any || s > score)
                {
                    best = candidates[i];
                    score = s;
                    any = true;
                }
            }
            return any;
        }

        /// <summary>Best score among the producing jobs: felling, cutting, mining.</summary>
        private static float BestOther(IList<Candidate> candidates, INeeds needs, GathererWeights w)
        {
            float s = 0f;
            foreach (Candidate c in candidates)
            {
                if (c.Job == Job.Fell || c.Job == Job.ChopLog || c.Job == Job.Mine)
                {
                    s = Math.Max(s, Score(c, needs, w));
                }
            }
            return s;
        }

        /// <summary>Parses "Wood:200,Stone:100" into a table; bad entries are skipped.</summary>
        public static Dictionary<string, int> ParseTargets(string s)
        {
            var d = new Dictionary<string, int>();
            foreach (string part in (s ?? "").Split(','))
            {
                int colon = part.IndexOf(':');
                if (colon > 0 && int.TryParse(part.Substring(colon + 1).Trim(), out int n))
                {
                    d[part.Substring(0, colon).Trim()] = n;
                }
            }
            return d;
        }
    }
}
