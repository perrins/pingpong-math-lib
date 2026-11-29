using System;
using System.Collections.Generic;
using UnityEngine;

namespace TableTennisPhysics
{
    public enum ShotFamily { Serve, Topspin, Backspin, Sidespin, Flat, Defensive }

    /// <summary>The kind of ball a stroke is normally played against.</summary>
    public enum ShotFeed { Topspin, Backspin, ShortBackspin, High, Fast }

    /// <summary>
    /// One named table tennis shot, described by what it does to the ball. Feed these numbers
    /// to <see cref="TableTennisBall.HitToward"/> (or SolveShot) to play it.
    /// </summary>
    [Serializable]
    public class TableTennisShot
    {
        public string name;
        public ShotFamily family;
        [TextArea] public string description;

        [Tooltip("Positive = topspin, negative = backspin.")]
        public float topspinRpm;
        [Tooltip("Positive curves to the right of travel, negative to the left.")]
        public float sidespinRpm;
        [Tooltip("Seconds from the bat to the bounce on the other side. Short = fast and flat, long = slow and high.")]
        public float flightTime;
        [Tooltip("How far past the net the ball should land, in metres (the table half is 1.37 long).")]
        public float depth;

        [Tooltip("Serves bounce once on the server's own side first.")]
        public bool isServe;
        public bool backhand;
        public ShotFeed feed;

        [Tooltip("Path of the bat through the ball, for animation: x across, y up, z forward.")]
        public Vector3 swing = new Vector3(0f, 1f, 3f);
        [Tooltip("Bat angle for animation: + closed, - open.")]
        public float batTilt;
    }

    /// <summary>
    /// The catalogue of shots a player can produce: serves, the topspin and backspin
    /// families, sidespin variations, flat hits and defensive shots. Spin and pace figures
    /// are typical values for a good club player, not measurements of any one person.
    /// </summary>
    public static class TableTennisShotLibrary
    {
        private static TableTennisShot[] _all;

        /// <summary>Every shot in the catalogue.</summary>
        public static TableTennisShot[] All
        {
            get { return _all ?? (_all = Build()); }
        }

        public static TableTennisShot Find(string name)
        {
            foreach (TableTennisShot shot in All)
                if (shot.name == name) return shot;
            return null;
        }

        /// <summary>A plain ball of the given kind, used to set up a stroke.</summary>
        public static TableTennisShot Feed(ShotFeed feed)
        {
            switch (feed)
            {
                case ShotFeed.Backspin: return Make("Feed: long backspin", ShotFamily.Backspin, "", -1500f, 0f, 0.75f, 1.05f, new Vector3(0f, -1f, 2f), -30f);
                case ShotFeed.ShortBackspin: return Make("Feed: short backspin", ShotFamily.Backspin, "", -1500f, 0f, 0.75f, 0.45f, new Vector3(0f, -1f, 2f), -30f);
                case ShotFeed.High: return Make("Feed: high ball", ShotFamily.Defensive, "", 500f, 0f, 1.3f, 0.9f, new Vector3(0f, 3f, 1f), -20f);
                case ShotFeed.Fast: return Make("Feed: fast topspin", ShotFamily.Topspin, "", 2000f, 0f, 0.5f, 1.05f, new Vector3(0f, 2f, 3.5f), 20f);
                default: return Make("Feed: medium topspin", ShotFamily.Topspin, "", 1500f, 0f, 0.7f, 1f, new Vector3(0f, 1.5f, 3f), 15f);
            }
        }

        private static TableTennisShot Make(string name, ShotFamily family, string description, float topspin, float sidespin,
            float flightTime, float depth, Vector3 swing, float tilt, ShotFeed feed = ShotFeed.Topspin, bool backhand = false)
        {
            return new TableTennisShot
            {
                name = name, family = family, description = description,
                topspinRpm = topspin, sidespinRpm = sidespin, flightTime = flightTime, depth = depth,
                swing = swing, batTilt = tilt, feed = feed, backhand = backhand,
                isServe = family == ShotFamily.Serve,
            };
        }

        private static TableTennisShot[] Build()
        {
            Vector3 serveSwing = new Vector3(0f, -1f, 2f);
            Vector3 sideServe = new Vector3(3f, -0.5f, 1.5f);
            Vector3 drive = new Vector3(0f, 1.5f, 3.5f);
            Vector3 loop = new Vector3(0f, 3.5f, 2f);
            Vector3 fastLoop = new Vector3(0f, 2.5f, 4f);
            Vector3 flick = new Vector3(0f, 1.5f, 2.5f);
            Vector3 push = new Vector3(0f, -1f, 2f);
            Vector3 chop = new Vector3(0f, -3.5f, 2f);
            Vector3 block = new Vector3(0f, 0.2f, 1.2f);
            Vector3 lob = new Vector3(0f, 3.5f, 1f);
            const ShotFamily S = ShotFamily.Serve, T = ShotFamily.Topspin, B = ShotFamily.Backspin,
                Sd = ShotFamily.Sidespin, F = ShotFamily.Flat, D = ShotFamily.Defensive;

            List<TableTennisShot> shots = new List<TableTennisShot>
            {
                // ---- Serves (the flight time is found by the serve solver, so it is not used)
                Make("Backspin serve (short)", S, "Stays low and short; hard to attack.", -2500f, 0f, 0f, 0.4f, serveSwing, -40f),
                Make("Heavy backspin serve", S, "Maximum backspin. The ball checks up sharply on the table.", -4000f, 0f, 0f, 0.55f, serveSwing, -50f),
                Make("Topspin serve (long, fast)", S, "Driven deep to the baseline with topspin.", 2500f, 0f, 0f, 1.15f, drive, 20f),
                Make("Pendulum serve", S, "Sidespin with backspin; curves away to the left.", -1500f, -2500f, 0f, 0.55f, sideServe, -25f),
                Make("Reverse pendulum serve", S, "The same action reversed; curves to the right.", -1500f, 2500f, 0f, 0.55f, new Vector3(-3f, -0.5f, 1.5f), -25f),
                Make("Tomahawk serve", S, "Sidespin with a little topspin, struck with the bat upright.", 1200f, 2500f, 0f, 0.9f, new Vector3(-3f, 0.5f, 1.5f), 0f),
                Make("Sidespin serve", S, "Pure sidespin, medium length.", 0f, -3000f, 0f, 0.7f, sideServe, 0f),
                Make("Float serve (no spin)", S, "Looks like backspin but carries none.", 0f, 0f, 0f, 0.6f, serveSwing, -20f),

                // ---- Topspin family
                Make("Forehand drive", T, "The basic attacking stroke: light topspin, medium pace.", 1500f, 0f, 0.55f, 0.95f, drive, 15f, ShotFeed.Topspin),
                Make("Backhand drive", T, "The same on the backhand wing.", 1500f, 0f, 0.55f, 0.95f, drive, 15f, ShotFeed.Topspin, true),
                Make("Forehand loop (slow, heavy spin)", T, "Brushed almost straight up against backspin; high arc that dips late and kicks.", 4500f, 0f, 0.75f, 0.9f, loop, 30f, ShotFeed.Backspin),
                Make("Backhand loop", T, "Heavy topspin from the backhand side against a push.", 3800f, 0f, 0.7f, 0.9f, loop, 30f, ShotFeed.Backspin, true),
                Make("Loop drive (power loop)", T, "Topspin with real pace: lower, faster, still dipping.", 4000f, 0f, 0.45f, 1.05f, fastLoop, 35f, ShotFeed.Topspin),
                Make("Loop kill", T, "The finishing topspin shot, as hard as it can be hit and still land.", 3500f, 0f, 0.36f, 1.1f, new Vector3(0f, 2f, 4.5f), 40f, ShotFeed.Topspin),
                Make("Counter-loop", T, "Topspin played back against topspin, away from the table.", 4500f, 0f, 0.5f, 1f, fastLoop, 40f, ShotFeed.Fast),
                Make("Forehand flick", T, "A short ball attacked over the table with a quick wrist action.", 2000f, 0f, 0.5f, 0.9f, flick, 10f, ShotFeed.ShortBackspin),
                Make("Banana flick", T, "Backhand flick around the side of the ball: topspin with sidespin, curving right.", 2500f, 2200f, 0.5f, 0.9f, new Vector3(-2f, 2f, 2f), 10f, ShotFeed.ShortBackspin, true),
                Make("Strawberry flick", T, "The reverse of the banana flick; curves the other way.", 1800f, -2200f, 0.5f, 0.9f, new Vector3(2f, 1.5f, 2f), 10f, ShotFeed.ShortBackspin, true),
                Make("Fishing", T, "A medium-high topspin return played from distance to stay in the rally.", 2000f, 0f, 1f, 1.05f, lob, 0f, ShotFeed.Fast),
                Make("Topspin lob", T, "A very high ball loaded with topspin so it kicks forward on landing.", 3000f, 0f, 1.3f, 1.1f, lob, -10f, ShotFeed.Fast),

                // ---- Backspin family
                Make("Forehand push (short)", B, "A gentle backspin touch kept short over the net.", -2000f, 0f, 0.7f, 0.35f, push, -35f, ShotFeed.ShortBackspin),
                Make("Backhand push (long)", B, "Backspin pushed deep to the baseline.", -2500f, 0f, 0.65f, 1.1f, push, -35f, ShotFeed.Backspin, true),
                Make("Heavy push", B, "A push with as much backspin as possible.", -3500f, 0f, 0.7f, 0.9f, new Vector3(0f, -2f, 2f), -40f, ShotFeed.Backspin),
                Make("Forehand chop", B, "The defender's stroke: heavy backspin from well back, floating long.", -4000f, 0f, 0.9f, 0.95f, chop, -40f, ShotFeed.Topspin),
                Make("Backhand chop", B, "Heavy backspin defence on the backhand.", -4000f, 0f, 0.9f, 0.95f, chop, -40f, ShotFeed.Topspin, true),
                Make("Chop block", B, "A block with a short downward cut, taking pace off and adding backspin.", -1500f, 0f, 0.55f, 0.7f, new Vector3(0f, -1.5f, 1f), -15f, ShotFeed.Fast),
                Make("Drop shot", B, "A soft touch that barely clears the net, to bring a defender in.", -800f, 0f, 0.8f, 0.25f, new Vector3(0f, -0.3f, 0.8f), -25f, ShotFeed.Backspin),

                // ---- Sidespin variations
                Make("Hook loop", Sd, "A loop struck around the outside of the ball; curves left.", 3000f, -2500f, 0.6f, 0.95f, new Vector3(2.5f, 2.5f, 2.5f), 25f, ShotFeed.Topspin),
                Make("Fade loop", Sd, "A loop struck around the inside of the ball; curves right.", 3000f, 2500f, 0.6f, 0.95f, new Vector3(-2.5f, 2.5f, 2.5f), 25f, ShotFeed.Topspin),
                Make("Sidespin push", Sd, "A push with the bat drawn across the ball.", -1500f, 2500f, 0.7f, 0.5f, new Vector3(-2.5f, -1f, 1.5f), -30f, ShotFeed.ShortBackspin),
                Make("Sidespin block", Sd, "A block with a sideways wipe to bend the return.", 300f, 2500f, 0.5f, 0.85f, new Vector3(-3f, 0f, 1f), 5f, ShotFeed.Fast),
                Make("Sidespin chop", Sd, "A chop with sidespin, drifting sideways as it floats.", -2500f, -2500f, 0.9f, 0.95f, new Vector3(2.5f, -3f, 1.5f), -35f, ShotFeed.Topspin),
                Make("Snake (sidespin lob)", Sd, "A lob with heavy sidespin that swerves in the air and jumps sideways.", 1500f, 4000f, 1.2f, 1f, new Vector3(-3f, 3f, 1f), -10f, ShotFeed.Fast),

                // ---- Flat and no-spin
                Make("Block", F, "The bat held still against a fast ball, using its pace.", 500f, 0f, 0.5f, 0.85f, block, 10f, ShotFeed.Fast),
                Make("Punch block", F, "An active block, pushed forward for extra pace.", 800f, 0f, 0.4f, 1.05f, new Vector3(0f, 0.3f, 2.5f), 10f, ShotFeed.Fast),
                Make("Flat hit", F, "Hit straight through the ball with almost no spin.", 300f, 0f, 0.4f, 1.05f, new Vector3(0f, 0.3f, 4.5f), 5f, ShotFeed.Topspin),
                Make("Smash", F, "A high ball hit down as hard as possible.", 300f, 0f, 0.28f, 1f, new Vector3(0f, -1f, 6f), 20f, ShotFeed.High),
                Make("Float push (no spin)", F, "A push action with no spin on the ball, to draw an error.", 0f, 0f, 0.7f, 0.6f, push, -25f, ShotFeed.ShortBackspin),

                // ---- Defensive
                Make("Lob", D, "A very high, deep ball to buy time.", 1000f, 0f, 1.4f, 1.15f, lob, -20f, ShotFeed.Fast),
            };
            return shots.ToArray();
        }
    }
}
