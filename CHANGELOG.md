# Changelog

All notable changes to this package are documented here.
The format follows [Keep a Changelog](https://keepachangelog.com/en/1.1.0/) and the package uses [Semantic Versioning](https://semver.org/).

## [Unreleased]

### Added
- `PolygonAmbienceWwiseEmitter` (assembly `PolygonAmbience.Wwise`, compiled only when `WWISE_2024_OR_LATER` is defined): loads a bank, posts a looping event, sends the polygon sources with `SetMultiplePositions` (MultiDirections) and drives a Spatial Mix RTPC (0 = 2D inside … 100 = 3D) and an optional Volume RTPC (100 at the boundary … 0 at the falloff distance).
- Menu item GameObject → Audio → Polygon Ambience Area (Wwise).
- `PolygonAmbienceArea` component: built-in star or `PolygonShape` asset, per-axis size in meters, world-space
  query API (`Query`) returning signed distance, 2D/3D spatial blend and boundary source positions; gizmo outline.
- `PolygonShape` asset (normalized, CCW) with `Assets → Create → Audio → Polygon Ambience → Polygon Shape`.
- Editor: custom inspector, Scene view X/Z size handles, listener readout (inside/outside, 3D blend, source count).
- Debug listener: the rendering camera (`Camera.main`, i.e. the player's first-person camera) by default, or an
  assigned `Debug Listener` transform. Gizmos draw listener → source lines in the Scene and Game views.
- `PolygonAmbienceVisualizer`: play-mode outline on the ground, a beam per active source (green primary, yellow
  secondary) and a HUD readout, driven by the debug listener.
- Menus: `GameObject → Audio → Polygon Ambience Area` and `Component → Audio → Polygon Ambience → Polygon Ambience Area`.
- `PolygonMath`: allocation-free point-in-polygon, signed distance, and boundary source selection
  (local minima of the perimeter distance, secondary-distance ratio, line-of-sight filter, merge, cap).
- `StarShapeGenerator`: normalized n-pointed star outlines (default regular pentagram).
- EditMode tests covering star, C-shape, scaling, line-of-sight, degenerate input, shape normalization and area queries
  (transform position / rotation / scale, blend ramp, asset changes).
