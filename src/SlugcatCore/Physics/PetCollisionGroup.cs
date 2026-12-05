using System;
using System.Collections.Generic;
using RainWorldDesktopPet.Core;

namespace RainWorldDesktopPet.Physics
{
    /// <summary>
    /// Body-to-body collision between pets sharing a screen or page. Every pet
    /// in the group resolves its own share of each overlap during its own
    /// fixed tick (PetSimulation calls ResolveFor right after Slugcat.Step), so
    /// pets that advance one after another still end up fully separated:
    /// each moves by its mass share, and the shares of a pair add up to one.
    /// A Slugcat held by the mouse is never pushed; the others make way.
    /// Off by default, which keeps the original behavior (pets pass through).
    /// </summary>
    public sealed class PetCollisionGroup
    {
        private readonly List<PetSimulation> members = new List<PetSimulation>();

        public bool Enabled { get; set; }
        public int Count { get { return members.Count; } }

        public void Add(PetSimulation pet)
        {
            if (pet == null) throw new ArgumentNullException("pet");
            if (!members.Contains(pet)) members.Add(pet);
            pet.CollisionGroup = this;
        }

        public void Remove(PetSimulation pet)
        {
            if (pet == null) return;
            members.Remove(pet);
            if (pet.CollisionGroup == this) pet.CollisionGroup = null;
        }

        public void Clear()
        {
            for (int i = 0; i < members.Count; i++)
                if (members[i].CollisionGroup == this) members[i].CollisionGroup = null;
            members.Clear();
        }

        /// <summary>Pushes <paramref name="self"/>'s body chunks out of every other member's.</summary>
        internal void ResolveFor(PetSimulation self)
        {
            if (!Enabled || self.Slugcat.IsGrabbed) return;
            int selfIndex = members.IndexOf(self);
            BodyChunk[] mine = self.Slugcat.BodyChunks;
            for (int m = 0; m < members.Count; m++)
            {
                PetSimulation other = members[m];
                if (other == self) continue;
                bool otherHeld = other.Slugcat.IsGrabbed;
                BodyChunk[] theirs = other.Slugcat.BodyChunks;
                for (int i = 0; i < mine.Length; i++)
                {
                    for (int j = 0; j < theirs.Length; j++)
                        Separate(mine[i], theirs[j], otherHeld, selfIndex < m);
                }
            }
        }

        private static void Separate(BodyChunk a, BodyChunk b, bool otherHeld, bool selfFirst)
        {
            double minimum = a.Radius + b.Radius;
            Vec2 delta = a.Position - b.Position;
            double distanceSquared = delta.LengthSquared;
            if (distanceSquared >= minimum * minimum) return;

            double distance = Math.Sqrt(distanceSquared);
            // Exactly on top of each other: split vertically, in opposite
            // directions for the two pets (simulation Y points down).
            Vec2 normal = distance > 0.000001
                ? delta / distance
                : new Vec2(0.0, selfFirst ? -1.0 : 1.0);
            double share = otherHeld ? 1.0 : b.Mass / Math.Max(0.000001, a.Mass + b.Mass);
            double overlap = minimum - distance;

            a.Position += normal * (overlap * share);
            // Remove this chunk's share of the closing speed (an inelastic bump).
            double closing = Vec2.Dot(a.Velocity - b.Velocity, normal);
            if (closing < 0.0) a.Velocity -= normal * (closing * share);
        }
    }
}
