using System;
using System.Collections.Generic;
using UnityEngine;

namespace RatchetImport
{
    /// <summary>
    /// The Galactic Rangers' ship letting Ratchet out and flying off. The game moves it in
    /// code, so there is no recording to read: these scenes are rebuilt from the parked ship
    /// in the level with the same timing as in Replanetizer (LibReplanetizer/Scenes/Dropship.cs).
    /// Keep the two alike.
    ///
    /// Worked out in game space, Z up, and converted when stored.
    /// </summary>
    internal static class RCDropship
    {
        internal const short Controller = 0x1ADD;
        private const short Door = 0x191F;
        private const short Platform = 0x1920;
        private const float TakeoffLength = 7.5f;
        private const float DropoffLength = 9.5f;
        private const float HalfTangent = 0.4663f; // 50 degrees

        private static readonly Vector3 Up = new Vector3(0f, 0f, 1f);
        private static readonly short[] HullTies = { 0x1A67, 0x1A68, 0x1A6A };
        private static readonly short[] PartMobies = { Door, Platform, 0x1921, 0x1923, 0x1925, 0x1DF2 };

        /// <summary>A rotation followed by a move.</summary>
        private struct Rigid
        {
            public Quaternion rotation;
            public Vector3 position;

            public Vector3 Point(Vector3 p)
            {
                return rotation * p + position;
            }
        }

        private sealed class Part
        {
            public RCMobyEntry entry;
            public RCPlacement placement;
            public Matrix4x4 matrix;
            public Vector3 position;
            public readonly List<Vector3> vertices = new List<Vector3>();
        }

        /// <summary>The parked ship at one continue point.</summary>
        private sealed class Rig
        {
            public Vector3 pivot, forward, right, hinge, center;
            public float front;
            public readonly List<Part> parts = new List<Part>();
        }

        // ------------------------------------------------------------- finding

        public static List<RCCutsceneRef> Find(RCEngineFile engine)
        {
            var result = new List<RCCutsceneRef>();
            int count = Controllers(new RCLevelFile(engine)).Count;
            if (count == 0)
                return result;

            RCCutsceneRef landing = LandingScene(engine);
            if (landing != null)
                result.Add(new RCCutsceneRef
                {
                    kind = RCCutsceneKind.Dropoff, path = engine.LevelDirectory, levelEngine = engine.enginePath,
                    label = "level start", actors = "Ratchet and the Rangers jump out"
                });

            for (int i = 0; i < count; i++)
                result.Add(new RCCutsceneRef
                {
                    kind = RCCutsceneKind.Takeoff, path = engine.LevelDirectory, levelEngine = engine.enginePath,
                    index = i, label = "continue point", actors = "Galactic Rangers Dropship"
                });

            return result;
        }

        private static List<Vector3> Controllers(RCLevelFile level)
        {
            List<RCPlacement> mobies = level.ReadMobies().FindAll(m => m.modelId == Controller);
            var result = new List<Vector3>();
            if (mobies.Count == 0)
                return result;

            List<RCPlacement> hulls = level.ReadTies().FindAll(t => Array.IndexOf(HullTies, t.modelId) >= 0);
            foreach (RCPlacement moby in mobies)
            {
                if (hulls.Exists(h => (Position(h) - Position(moby)).magnitude < 1f))
                    result.Add(Position(moby));
            }

            return result;
        }

        /// <summary>The first scene with Ratchet in it begins where he and the Rangers land.</summary>
        private static RCCutsceneRef LandingScene(RCEngineFile engine)
        {
            string ratchet = RCCutscene.ActorName(0, engine.game);
            return RCCutscene.InLevel(engine.enginePath, engine.game)
                .Find(s => Array.IndexOf(s.actors.Split(new[] { ", " }, StringSplitOptions.None), ratchet) >= 0);
        }

        // --------------------------------------------------------------- tools

        private static Vector3 Position(RCPlacement placement)
        {
            return RCMobyFactory.SwapYZ((Vector3) placement.matrix.GetColumn(3));
        }

        private static Quaternion Turn(Vector3 axis, float radians)
        {
            Vector3 v = axis.normalized * Mathf.Sin(radians * 0.5f);
            return new Quaternion(v.x, v.y, v.z, Mathf.Cos(radians * 0.5f));
        }

        private static float Smooth(float a, float b, float t)
        {
            float x = Mathf.Clamp01((t - a) / (b - a));
            return x * x * (3f - 2f * x);
        }

        private static float Radians(float degrees)
        {
            return degrees * Mathf.Deg2Rad;
        }

        private static Rig FindRig(RCEngineFile engine, RCLevelFile level, Vector3 pivot)
        {
            var rig = new Rig { pivot = pivot };
            AddParts(rig, engine, engine.GetEntries(RCModelKind.Tie), level.ReadTies(), HullTies, 1f);
            int hullParts = rig.parts.Count;
            AddParts(rig, engine, engine.GetEntries(RCModelKind.Moby), level.ReadMobies(), PartMobies, 14f);

            Part door = rig.parts.Find(p => p.entry.kind == RCModelKind.Moby && p.entry.modelId == Door);
            Vector3 forward = door != null ? door.position - pivot : Vector3.right;
            forward.z = 0f;
            rig.forward = forward.magnitude < 0.1f ? Vector3.right : forward.normalized;
            rig.right = Vector3.Cross(rig.forward, Up).normalized;

            Vector3 min = pivot - Vector3.one;
            Vector3 max = pivot + Vector3.one;
            float front = float.NegativeInfinity;
            bool any = false;

            for (int i = 0; i < hullParts; i++)
            {
                foreach (Vector3 v in rig.parts[i].vertices)
                {
                    min = any ? Vector3.Min(min, v) : v;
                    max = any ? Vector3.Max(max, v) : v;
                    front = Mathf.Max(front, Vector3.Dot(v - pivot, rig.forward));
                    any = true;
                }
            }

            rig.center = (min + max) * 0.5f;
            Vector3 size = max - min;
            float length = Mathf.Max(4f, size.x * Mathf.Abs(rig.forward.x) + size.y * Mathf.Abs(rig.forward.y));
            rig.front = any ? front : length * 0.5f;

            // The door turns about the middle of its bottom edge.
            rig.hinge = pivot + rig.forward * (length * 0.5f);
            if (door != null && door.vertices.Count > 0)
            {
                float low = float.PositiveInfinity;
                float high = float.NegativeInfinity;
                foreach (Vector3 v in door.vertices)
                {
                    low = Mathf.Min(low, v.z);
                    high = Mathf.Max(high, v.z);
                }

                List<Vector3> bottom = door.vertices.FindAll(v => v.z <= low + 0.15f * (high - low));
                rig.hinge = Mean(bottom);
            }

            return rig;
        }

        private static void AddParts(Rig rig, RCEngineFile engine, List<RCMobyEntry> entries, List<RCPlacement> placements,
            short[] ids, float reach)
        {
            foreach (RCPlacement placement in placements)
            {
                if (Array.IndexOf(ids, placement.modelId) < 0 || (Position(placement) - rig.pivot).magnitude >= reach)
                    continue;

                RCMobyEntry entry = entries.Find(e => e.modelId == placement.modelId && e.HasModel);
                RCMobyModel model = entry == null ? null : engine.ReadMoby(entry);
                if (model == null || model.VertexCount == 0)
                    continue;

                var part = new Part
                {
                    entry = entry,
                    placement = placement,
                    matrix = RCMobyFactory.SwapYZ(placement.matrix),
                    position = Position(placement)
                };

                foreach (Vector3 v in model.positions)
                    part.vertices.Add(part.matrix.MultiplyPoint3x4(v * model.size));
                rig.parts.Add(part);
            }
        }

        private static Vector3 Mean(List<Vector3> points)
        {
            Vector3 sum = Vector3.zero;
            foreach (Vector3 p in points)
                sum += p;
            return sum / Mathf.Max(1, points.Count);
        }

        /// <summary>Hands the ship's parts to the scene: the door and platform to the door's mover, the rest to the ship's.</summary>
        private static void AddProps(RCCutscene scene, Rig rig, bool replace)
        {
            foreach (Part part in rig.parts)
            {
                short id = part.entry.modelId;
                bool moby = part.entry.kind == RCModelKind.Moby;
                bool door = moby && (id == Door || id == Platform);

                scene.props.Add(new RCCutsceneProp
                {
                    modelId = id,
                    entry = part.entry,
                    name = PartName(id),
                    mover = door ? 1 : 0,
                    matrix = RCMobyFactory.SwapYZ(Matrix4x4.Translate(door ? -rig.hinge : -rig.pivot) * part.matrix),
                    replaces = replace ? part.placement.id : -1
                });
            }
        }

        private static string PartName(short id)
        {
            switch (id)
            {
                case 0x1A67: return "Dropship Hull Front";
                case 0x1A68: return "Dropship Hull Rear";
                case 0x1A6A: return "Dropship Interior";
                case Door: return "Dropship Door";
                case Platform: return "Dropship Platform";
                default: return "Dropship Light";
            }
        }

        private static void Add(RCCutsceneMover mover, Quaternion rotation, Vector3 position)
        {
            mover.positions.Add(RCMobyFactory.SwapYZ(position));
            mover.rotations.Add(RCMobyFactory.SwapYZ(rotation));
        }

        private static RCCameraFrame LookAt(Vector3 from, Vector3 to)
        {
            return new RCCameraFrame
            {
                position = RCMobyFactory.SwapYZ(from),
                rotation = Quaternion.LookRotation(RCMobyFactory.SwapYZ(to - from), Vector3.up),
                fieldOfView = 2f * Mathf.Atan(HalfTangent) * Mathf.Rad2Deg
            };
        }

        // ------------------------------------------------------------- takeoff

        public static RCCutscene Takeoff(RCEngineFile engine, int index)
        {
            var level = new RCLevelFile(engine);
            Rig rig = FindRig(engine, level, Controllers(level)[index]);

            var scene = new RCCutscene();
            var ship = new RCCutsceneMover { name = "Dropship" };
            var door = new RCCutsceneMover { name = "Dropship_Door" };
            scene.movers.Add(ship);
            scene.movers.Add(door);

            Vector3 hingeAxis = Vector3.Cross(Up, rig.forward);
            int frames = Mathf.RoundToInt(TakeoffLength * RCCutscene.ActorRate) + 1;
            float step = 1f / RCCutscene.ActorRate;
            Vector3 travel = Vector3.zero;
            var path = new List<Rigid>();

            for (int f = 0; f < frames; f++)
            {
                float t = f * step;

                float lift = 11f * Smooth(0.9f, 2.6f, t);
                float bob = 0.12f * Mathf.Sin(t * 3.1f) * Smooth(1f, 2f, t) * (1f - Smooth(3.5f, 4.5f, t));
                float turned = Smooth(1.3f, 4.8f, t);

                // Round to the right and away from the camera.
                Quaternion yaw = Turn(Up, -Mathf.PI * turned);
                Quaternion roll = Turn(rig.forward, Radians(20f) * Mathf.Sin(Mathf.PI * turned));
                Quaternion pitch = Turn(rig.right, Radians(14f) * Smooth(1.3f, 2.4f, t));

                travel += (yaw * rig.forward + Up * 0.35f) * (10f * Smooth(3.6f, 5f, t) * step);

                Quaternion rotation = yaw * pitch * roll;
                Vector3 position = rig.pivot + Up * (lift + bob) + travel;
                var at = new Rigid { rotation = rotation, position = position - rotation * rig.pivot };
                path.Add(at);
                Add(ship, rotation, position);

                // Starts lowered like a ramp, about 95 degrees.
                float open = 1.65f * (1f - Smooth(0.75f, 1.5f, t));
                Add(door, rotation * Turn(hingeAxis, open), at.Point(rig.hinge));
            }

            AddProps(scene, rig, true);

            // On the ground in front of the ship, following it a little late.
            Vector3 eye = rig.pivot + rig.forward * (rig.front + 9f) + rig.right * 2f;
            eye.z = rig.hinge.z + 2f;
            Vector3 look = rig.center;

            int cameraFrames = Mathf.RoundToInt(TakeoffLength * RCCutscene.CameraRate) + 1;
            for (int f = 0; f < cameraFrames; f++)
            {
                int a, b;
                float blend = RCCutscene.FrameAt(f / RCCutscene.CameraRate, frames, out a, out b);
                Vector3 target = Vector3.Lerp(path[a].Point(rig.center), path[b].Point(rig.center), blend);
                look = f == 0 ? target : Vector3.Lerp(look, target, 1f - Mathf.Exp(-5f / RCCutscene.CameraRate));
                scene.camera.Add(LookAt(eye, look));
            }

            return scene;
        }

        // ------------------------------------------------------------ drop-off

        public static RCCutscene Dropoff(RCEngineFile engine)
        {
            var level = new RCLevelFile(engine);
            RCCutscene landing = RCCutscene.Load(LandingScene(engine), engine);
            Rig rig = FindRig(engine, level, Controllers(level)[0]);

            // The people of the landing scene jump; small things next to them come along.
            List<RCCutsceneActor> source = landing.actors.FindAll(a => a.positions.Count > 0 && a.positions[0].sqrMagnitude > 1f);
            var order = new List<RCCutsceneActor>(source);
            order.Sort((a, b) =>
            {
                int first = (a.modelId == 0 ? 0 : 1).CompareTo(b.modelId == 0 ? 0 : 1);
                if (first == 0)
                    first = b.boneCount.CompareTo(a.boneCount);
                return first != 0 ? first : source.IndexOf(a).CompareTo(source.IndexOf(b));
            });

            var leaders = new List<RCCutsceneActor>();
            var leaderOf = new Dictionary<RCCutsceneActor, RCCutsceneActor>();
            foreach (RCCutsceneActor actor in order)
            {
                RCCutsceneActor near = leaders.Find(l =>
                    (l.positions[0] - actor.positions[0]).magnitude < (actor.boneCount < 20 ? 2.5f : 0.8f));
                if (near == null)
                    leaders.Add(actor);
                leaderOf[actor] = near ?? actor;
            }

            List<Vector3> spots = leaders.ConvertAll(l => RCMobyFactory.SwapYZ(l.positions[0]));
            Vector3 group = Mean(spots);
            float ground = float.PositiveInfinity;
            foreach (Vector3 spot in spots)
                ground = Mathf.Min(ground, spot.z);

            // Fly in from the open side, towards the middle of the level.
            List<Vector3> scenery = level.ReadTies().ConvertAll(Position).FindAll(p => (p - group).magnitude > 1f);
            Vector3 heading = scenery.Count > 0 ? Mean(scenery) - group : Vector3.right;
            heading.z = 0f;
            heading = heading.magnitude > 1f ? heading.normalized : Vector3.right;
            Vector3 right = Vector3.Cross(heading, Up).normalized;

            float align = Mathf.Atan2(Vector3.Dot(Vector3.Cross(rig.forward, heading), Up), Vector3.Dot(rig.forward, heading));
            Quaternion aligned = Turn(Up, align);
            Vector3 hinge = aligned * (rig.hinge - rig.pivot);

            // The edge of the door ends up behind the group, 4.5 above the ground.
            Vector3 hover = group - heading * 2.5f - new Vector3(hinge.x, hinge.y, 0f);
            hover.z = ground + 4.5f - hinge.z;
            Vector3 start = hover - heading * 90f + Up * 22f;
            Vector3 hingeAxis = Vector3.Cross(Up, rig.forward);

            // The camera stands to the right, so the ship leaves to the left.
            const float Leave = 1.7f;

            var scene = new RCCutscene();
            var ship = new RCCutsceneMover { name = "Dropship" };
            var door = new RCCutsceneMover { name = "Dropship_Door" };
            scene.movers.Add(ship);
            scene.movers.Add(door);

            int frames = Mathf.RoundToInt(DropoffLength * RCCutscene.ActorRate) + 1;
            float step = 1f / RCCutscene.ActorRate;
            var path = new List<Rigid>();
            Vector3 travel = Vector3.zero;

            for (int f = 0; f < frames; f++)
            {
                float t = f * step;
                Vector3 position = Vector3.Lerp(start, hover, 1f - Mathf.Pow(1f - Mathf.Clamp01(t / 2.8f), 3f));
                position += Up * (0.15f * Mathf.Sin(t * 2.7f) * Smooth(2.6f, 3.3f, t) * (1f - Smooth(5.6f, 6.2f, t)));

                Quaternion yaw = Turn(Up, Leave * Smooth(6f, 8f, t));
                travel += (yaw * heading + Up * 0.4f) * (40f * Smooth(6.3f, 8.4f, t) * step)
                    + Up * (3f * step * Smooth(5.9f, 6.7f, t));
                position += travel;

                float pitch = -Radians(4f) * (1f - Smooth(1.6f, 2.4f, t))
                    + Radians(10f) * Smooth(1.8f, 2.7f, t) * (1f - Smooth(2.9f, 3.7f, t))
                    + Radians(8f) * Smooth(6.2f, 7.4f, t);
                float roll = Radians(-14f) * Mathf.Sin(Mathf.PI * Smooth(6f, 8f, t));

                Quaternion rotation = yaw * Turn(right, pitch) * Turn(heading, roll) * aligned;
                var at = new Rigid { rotation = rotation, position = position - rotation * rig.pivot };
                path.Add(at);
                Add(ship, rotation, position);

                float open = 1.35f * Smooth(2.9f, 3.5f, t) * (1f - Smooth(5.6f, 6.2f, t));
                Add(door, rotation * Turn(hingeAxis, open), at.Point(rig.hinge));
            }

            // Copies: the parked ship at the continue point stays where it is.
            AddProps(scene, rig, false);

            foreach (RCCutsceneActor original in source)
            {
                RCCutsceneActor leader = leaderOf[original];
                int number = leaders.IndexOf(leader);
                Vector3 offset = RCMobyFactory.SwapYZ(original.positions[0]) - spots[number];
                List<Vector3> jump = JumpPath(rig, path, number, spots[number], step);

                var actor = new RCCutsceneActor { modelId = original.modelId, boneCount = original.boneCount };
                for (int f = 0; f < frames; f++)
                {
                    actor.frames.Add(original.frames[0]);
                    actor.positions.Add(RCMobyFactory.SwapYZ(jump[f] + offset));
                }

                scene.actors.Add(actor);
            }

            // On the ground in front of the group, looking back at the ship.
            Vector3 eye = group + heading * 11f + right * 5f + Up * 1.7f;
            Vector3 look = Vector3.zero;
            int cameraFrames = Mathf.RoundToInt(DropoffLength * RCCutscene.CameraRate) + 1;

            for (int f = 0; f < cameraFrames; f++)
            {
                float t = f / RCCutscene.CameraRate;
                Rigid at = path[Mathf.Min((int) (t * RCCutscene.ActorRate), frames - 1)];
                Vector3 action = (at.Point(rig.hinge) + group + Up) * 0.5f;
                Vector3 target = Vector3.Lerp(at.Point(rig.center), action, Smooth(3f, 4f, t) * (1f - Smooth(5.8f, 6.8f, t)));
                look = f == 0 ? target : Vector3.Lerp(look, target, 1f - Mathf.Exp(-4f / RCCutscene.CameraRate));
                scene.camera.Add(LookAt(eye, look));
            }

            return scene;
        }

        /// <summary>Stand in the cabin, run to the door, jump down onto the spot.</summary>
        private static List<Vector3> JumpPath(Rig rig, List<Rigid> ship, int number, Vector3 land, float step)
        {
            const float Air = 0.9f;
            float side = (number % 3 - 1) * 1.1f;
            Vector3 inside = rig.hinge - rig.forward * (2.2f + 1.3f * (number / 3)) + rig.right * side + Up * 0.35f;
            Vector3 edge = rig.hinge + rig.forward * 0.6f + rig.right * (side * 0.6f) + Up * 0.35f;
            float jump = 3.7f + 0.35f * number;

            var result = new List<Vector3>();
            Vector3 from = Vector3.zero;

            for (int f = 0; f < ship.Count; f++)
            {
                float t = f * step;

                if (t < jump)
                {
                    from = ship[f].Point(edge);
                    result.Add(ship[f].Point(Vector3.Lerp(inside, edge, Smooth(jump - 0.45f, jump, t))));
                    continue;
                }

                float k = Mathf.Clamp01((t - jump) / Air);
                result.Add(Vector3.Lerp(from, land, k) + Up * (5.2f * k * (1f - k)));
            }

            return result;
        }
    }
}
