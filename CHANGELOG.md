# Changelog

All notable changes to this package are documented here.
The format follows [Keep a Changelog](https://keepachangelog.com/en/1.1.0/) and the package uses [Semantic Versioning](https://semver.org/).

## [Unreleased]

### Added
- `PolygonAmbienceArea` component: built-in star or `PolygonShape` asset, per-axis size in meters, world-space
  query API (`Query`) returning signed distance, 2D/3D spatial blend and boundary source positions; gizmo outline.
- `PolygonShape` asset (normalized, CCW) with `Assets → Create → Audio → Polygon Ambience → Polygon Shape`.
- Editor: custom inspector, Scene view X/Z size handles, draggable preview listener showing sources and blend.
- Menus: `GameObject → Audio → Polygon Ambience Area` and `Component → Audio → Polygon Ambience → Polygon Ambience Area`.
- `PolygonMath`: allocation-free point-in-polygon, signed distance, and boundary source selection
  (local minima of the perimeter distance, secondary-distance ratio, line-of-sight filter, merge, cap).
- `StarShapeGenerator`: normalized n-pointed star outlines (default regular pentagram).
- EditMode tests covering star, C-shape, scaling, line-of-sight, degenerate input, shape normalization and area queries
  (transform position / rotation / scale, blend ramp, asset changes).
