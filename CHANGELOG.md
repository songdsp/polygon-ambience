# Changelog

All notable changes to this package are documented here.
The format follows [Keep a Changelog](https://keepachangelog.com/en/1.1.0/) and the package uses [Semantic Versioning](https://semver.org/).

## [Unreleased]

### Added
- `PolygonMath`: allocation-free point-in-polygon, signed distance, and boundary source selection
  (local minima of the perimeter distance, secondary-distance ratio, line-of-sight filter, merge, cap).
- `StarShapeGenerator`: normalized n-pointed star outlines (default regular pentagram).
- EditMode tests covering star, C-shape, scaling, line-of-sight and degenerate input cases.
