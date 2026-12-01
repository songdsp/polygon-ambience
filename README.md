# Polygon Ambience

Polygon-shaped ambience zones for Unity.

- **Inside** the polygon the ambience plays **2D** (speaker panning, no direction).
- **Outside** it becomes **3D**, emitted from the **nearest point on the boundary**.
- When the listener stands in the **mouth of a notch** (e.g. between the two tips of the built-in shape) and can see
  both of its walls, it is emitted from the nearest point on **both walls** at once, with a smooth fade in / out of
  the second direction. Notches are known in advance from the shape; next to a convex part there is always a single
  source.
- The 2D ↔ 3D transition is a continuous crossfade over a configurable band outside the boundary.

> Status: early development (0.x). The geometry core is done; components, menus and the Wwise emitter are in progress.

## Requirements

| | |
|---|---|
| Unity | 6000.0 or newer |
| Wwise Unity Integration | 2024.1 or newer (optional — see below). Verified on 2025.1.11. |

The package has two layers:

- **Core** (`PolygonAmbience` assembly) — shapes, geometry, gizmos, editor tools. No audio middleware dependency.
- **Wwise** (`PolygonAmbience.Wwise` assembly) — compiled only when the `WWISE_2024_OR_LATER` scripting define
  is present. The Wwise Setup Wizard adds it automatically. Projects without Wwise compile fine; the Wwise components simply don't appear.

## Installation

Package Manager → **+** → **Add package from git URL…**

```
https://github.com/<owner>/polygon-ambience.git#v0.1.0
```

or add to `Packages/manifest.json`:

```json
"com.songyuan.polygon-ambience": "https://github.com/<owner>/polygon-ambience.git#v0.1.0"
```

Git must be on your `PATH`. For a private repository use the SSH form `git@github.com:<owner>/polygon-ambience.git#v0.1.0`.

## Usage

- **GameObject → Audio → Polygon Ambience (Wwise)** creates a ready-to-use zone (default: 8 × 8 m pentagram) at the Scene view pivot.
- **Component → Audio → Polygon Ambience → …** adds the components to the selected GameObject.

### Seeing it work

- The zone's **debug listener** is the rendering camera (`Camera.main`, the camera tagged `MainCamera` — normally the
  player's first-person camera). Assign **Debug Listener** on the Area to use another transform.
- Gizmos draw lines from the listener to each active source (green = primary, yellow = secondary).
- Add **Component → Audio → Polygon Ambience → Polygon Ambience Visualizer** to see the outline, a beam at each source
  and a HUD readout in the game view while you walk around in Play mode.

## Wwise setup

The package does not ship Wwise project content. In your Wwise project:

1. On the ambience sound (looping): **Positioning → 3D Spatialization = Position**, Listener Relative Routing on.
2. Create a Game Parameter (e.g. `Polygon_SpatialMix`, range 0–100) and use it as an RTPC on
   **Speaker Panning / 3D Spatialization Mix** (0 = pure 2D, 100 = pure 3D).
3. Use an Attenuation with a **Spread** curve that is high near 0 m (e.g. 100 % → 15 % at 20 m).
4. Assign the Play Event and the RTPC on the Polygon Ambience Wwise Emitter component.

Multiple positions are sent with `AkMultiPositionType.MultiPositionType_MultiDirections`, which takes the maximum
per speaker, so two nearby boundary points widen the sound without making it louder.

## Running the tests in a consumer project

Add the package to `testables` in `Packages/manifest.json`:

```json
"testables": ["com.songyuan.polygon-ambience"]
```

Then run the **PolygonAmbience.Tests** EditMode tests from the Test Runner.

## Documentation

Design and build spec: [`Documentation~/BuildSpec.md`](Documentation~/BuildSpec.md).

## License

[MIT](LICENSE.md)
