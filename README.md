# MyWpfCentralForceSimulation

![Animation of the simulation](Doc/Animation.gif)

A small WPF application (.NET 8, Windows) that simulates a body moving in the
central force field of a fixed Sun. With Newton's law of gravitation

```
F(r) = Gama * (m1 * m2) / r^2
```

the Earth runs around the Sun on a circle, an ellipse or an escape orbit,
depending on the start velocity. The force law is not hard-wired: you can type
your own formula for `F(r)` and see what happens, for example a `1/r^3` term,
a spring force or a `Sin` ripple.

## Features

- Free formula for the force `F(r)` (variables `m1`, `m2`, `r`, `Gama`),
  evaluated with [NCalc](https://github.com/ncalc/ncalc)
- Persistent formula list with ready-made examples (rosette orbits, perihelion
  precession, repulsive core, Hooke, Yukawa, ...), `Restore Defaults` and
  `Delete All Items`
- `Circular Orbit` button: computes the start velocity for an exactly circular
  orbit from the current formula, `v0 = sqrt(r * F(r) / m2)`
- Start / Stop / Reset; Stop and Start continue with the current velocity
- Zoom (mouse wheel), pan (drag the background), fit the whole orbit
  (double-click), drag Sun and Earth with the mouse
- Orbit trail, contact radius of Sun and Earth ("Earth hit the Sun")
- Live diagnostics: angular momentum `L/m2` and energy `E/m2` with their drift
  since the start, so you can tell numerical error from physics
- Built-in help window (`Help` button or `F1`)

## Requirements

- Windows
- [.NET 8 SDK](https://dotnet.microsoft.com/download/dotnet/8.0) to build
  (the .NET 8 Desktop Runtime is enough to run a build)

## Build and run

```
git clone https://github.com/uhwgmxorg/MyWpfCentralForceSimulation.git
cd MyWpfCentralForceSimulation
dotnet run --project MyWpfCentralForceSimulation
```

Or open `MyWpfCentralForceSimulation.sln` in Visual Studio and press F5.

## Quick start

1. Press **Circular Orbit**, then **Start**. The Earth runs on a circle.
2. Press **Circular Orbit** again, lower **V0** (for example to 80 % of the
   circular value) and press **Start**. You get an ellipse.
3. Pick another formula in the **Formula F** list, for example
   `Gama*m1*m2/r^2.2`, and start again. The ellipse now turns around the Sun
   (a rosette).

The `Help` button explains all fields and buttons.

## Formulas

| Formula | What you see |
|---|---|
| `Gama*((m1*m2)/(r^2))` | Newton: closed ellipses |
| `Gama*m1*m2/r^2.2` | slightly steeper: rosette orbit |
| `Gama*m1*m2*(1/r^2 + 50/r^3)` | perihelion precession |
| `Gama*m1*m2*(1/r^2 - 50/r^3)` | repulsive core: the Earth never reaches the Sun |
| `Gama*m2*r*0.001` | Hooke spring force: closed ellipses |
| `Gama*m1*m2/r^2*(1+0.3*Sin(r/10))` | radial ripples |
| `Gama*m1*m2/r^2*Exp(-r/200)` | screened (Yukawa) force |
| `Gama*m1*m2/r^3` | unstable: spiral into the Sun or escape |

Notes:

- Use `^` for powers and a decimal **point** (`2.5`, not `2,5`).
- `F > 0` attracts, `F < 0` repels.
- Only `1/r^2` and `F ~ r` give closed orbits (Bertrand's theorem). Every other
  law gives rosettes or spirals.

## Physics and numerics

- The Sun is fixed and does not react. Strictly speaking this is a one-body
  problem in a central field, which is a good approximation for `m1 >> m2`.
  The Earth's acceleration is `a = F(r) / m2`.
- Integration: velocity Verlet (kick-drift-kick), second order and symplectic.
  The time step is adaptive, `dt = 0.02 * min(sqrt(r/a), r/v)` limited to
  `[0.0001, 0.05]`, and depends only on the state, never on the frame rate. A
  run is therefore reproducible. `Time Scale` only sets how much simulated time
  passes per real second.
- For every central force the angular momentum is conserved exactly by this
  scheme; the energy is shown from a numerically integrated potential and
  works for any formula.
- Sun radius 20 and Earth radius 10 (world units): when they touch, the
  simulation stops.

## Files

| File | Purpose |
|---|---|
| `MainWindow.xaml(.cs)` | UI, simulation loop, integrator, diagnostics, view |
| `HelpWindow.xaml(.cs)` | help window with the short user guide |
| `ItemListToXml.cs` | load and save of the formula list |
| `ItemList.xml` | template of the formula list, copied next to the exe; the program saves its own copy there when it closes |
| `WindowsSettings.cs` | saves and restores the window position and size |
| `Doc/Animation.gif` | the animation shown above |
