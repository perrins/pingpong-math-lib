# Table Tennis Physics

A table tennis ball physics engine for Unity, written in C#. It models gravity, air drag,
the Magnus force (topspin dips, backspin floats, sidespin curves) and spin-aware bounces off
the table, net and rackets. Every part is adjustable by sliders, from realistic to arcade.

It does not use a Rigidbody. The ball runs its own integrator and collides with any collider
that carries a `TableTennisSurface` component.

## What is in the repository

| Path | Contents |
| --- | --- |
| `TableTennisUnity/Assets/TableTennisPhysics/Runtime` | The engine. Copy this folder into a Unity project to use it. |
| `TableTennisUnity/Assets/TableTennisPhysics/Demo` | Standalone test bench: table, bats, two rallying players, shot library tests. |
| `TableTennisUnity/Assets/TableTennisPhysics/Tests` | Unity Play Mode tests. |
| `TableTennisUnity/Assets/TableTennisPhysics/Editor` | Test bench build script and Rider setup. |
| `TableTennisUnity/Tools` | Shell scripts that build, run and test without opening the Unity editor. |
| `TestBench` | .NET console project that compiles the engine against a small Unity stand-in and checks it without Unity. |
| `.run` | JetBrains Rider run configurations for the three scripts. |

## Using the engine

1. Add `TableTennisBall` to the ball object. Do not add a Rigidbody.
2. Add `TableTennisSurface` to the table, net, rackets and floor, and set each one's Kind.
   Turn on Track Motion for rackets so a swing adds speed and spin.
3. Create a settings asset with Assets > Create > Table Tennis > Physics Settings and assign
   it to the ball. Drag Style from 0 (realistic) to 1 (arcade), or fine tune either preset.

```csharp
// Launch with 3000 rpm of topspin.
Vector3 spin = TableTennisBall.MakeSpin(Vector3.forward, 3000f);
ball.Launch(startPosition, new Vector3(0f, 2f, 8f), spin);

// Or land the ball on a chosen point after 0.6 seconds, with backspin and some sidespin.
ball.HitToward(targetOnTable, 0.6f, -2000f, 500f);

// Preview the path.
var points = new List<Vector3>();
ball.Predict(points, 1.5f);

ball.Bounced += info => Debug.Log(info.kind + " at " + info.point);
```

`TableTennisShotLibrary.All` lists 39 named shots (serves, loops, pushes, chops, flicks, lobs
and so on) with the spin, pace and depth used for each. The spin and pace figures are
estimates, not measurements.

## Running it

Requirements: Unity 6000.3.29f1 with Linux build support, the Unity Hub command line tool
(`unity`) on the path, and the .NET 10 SDK for the headless checks. The scripts were written
for and tested on Linux only.

```bash
TableTennisUnity/Tools/test-bench.sh         # build if needed, then open the test bench
TableTennisUnity/Tools/run-unity-tests.sh    # Play Mode tests, no editor window
TableTennisUnity/Tools/headless-checks.sh    # engine checks without Unity
```

In Rider, open this folder and use the Test Bench, Run Unity Tests or Headless Engine Checks
run configuration.

### Test bench

The app opens in random match play: two players pick random shots and try to win the point.
Press M or the RANDOM MATCH PLAY button to return to that mode at any time. The left panel
also has the physics experiments, the shot library (test shots one at a time or in
combination), camera views and all the physics sliders. Drag with the mouse to orbit, pan and
zoom.

Useful arguments: `-prove <file>` runs every experiment and library shot and writes the
results, `-style <0 to 1, or 2 for VR>`, `-experiment <n>`, `-view <0-4>`.

## Limits

- Rally and library shots are launched by a solver with animated arms. Only the Bat swing
  test hits the ball with a physically swung bat.
- The Valve Index setting is a tuning preset and physics step rate. The project has no
  headset rendering and has not been run in VR.
