# Changelog

All notable changes to this package are documented here.
The format follows [Keep a Changelog](https://keepachangelog.com/en/1.1.0/) and the package uses [Semantic Versioning](https://semver.org/).

## [Unreleased]

### Added
- `PolygonAmbienceWwiseEmitter` (assembly `PolygonAmbience.Wwise`, compiled only when `WWISE_2024_OR_LATER` is defined): loads a bank, posts a looping event, sends the polygon sources with `SetMultiplePositions` (MultiDirections) and drives a Spatial Mix RTPC (0 = 2D inside … 100 = 3D), an optional Volume RTPC (100 at the boundary … 0 at the falloff distance) and an optional Secondary RTPC (0 = one source … 100 = both sides of a notch).
- Second-source transition (`SecondarySourceBlend`, Area field `Secondary Transition Time`): when the listener enters a notch the second position glides from the primary source's direction to its own over the transition time (and back when leaving), and its 0–1 weight is sent to the middleware, so one voice never jumps.
- Menu item GameObject → Audio → Polygon Ambience Area (Wwise).
- `PolygonAmbienceArea` component: built-in shape (upper half of a regular hexagon + lower half of a pentagram with its two tips) or `PolygonShape` asset, per-axis size in meters, world-space
  query API (`Query`) returning signed distance, 2D/3D spatial blend and boundary source positions; gizmo outline.
- `PolygonShape` asset (normalized, CCW) with `Assets → Create → Audio → Polygon Ambience → Polygon Shape`.
- Editor: custom inspector, Scene view X/Z size handles, listener readout (inside/outside, 3D blend, source count).
- Debug listener: the rendering camera (`Camera.main`, i.e. the player's first-person camera) by default, or an
  assigned `Debug Listener` transform. Gizmos draw listener → source lines in the Scene and Game views.
- `PolygonAmbienceVisualizer`: play-mode outline on the ground, a beam per active source (green primary, yellow
  secondary) and a HUD readout, driven by the debug listener.
- Menus: `GameObject → Audio → Polygon Ambience Area` and `Component → Audio → Polygon Ambience → Polygon Ambience Area`.
- `PolygonMath`: allocation-free point-in-polygon, signed distance, notch detection and boundary source selection.
  Notches are precomputed with the shape: the boundary is cut at convex vertices, and edges joined only by reflex
  vertices form one notch. Per query, the nearest edge gives the primary source; the second edge is the nearest one that faces the listener and is not hidden by the shape (a vertex tie counts both edges as nearest); if they belong to the same notch both give a
  source, otherwise only the nearest edge does.
- `DefaultShapeGenerator`: the built-in half hexagon + half star (star inner ratio adjustable, three notches).
- EditMode tests covering the default shape, notch detection, C-shape, scaling, degenerate input, the secondary blend, shape normalization and area queries
  (transform position / rotation / scale, blend ramp, asset changes).
