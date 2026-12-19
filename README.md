# Evergine Cesium

Reusable C# components for an Evergine Direct3D 11 globe renderer, developed and validated in Win_JapanMap.

## Projects

- `CommonGeoRenderer.Abstractions` defines geographic camera, terrain, and interpolated aircraft rendering contracts.
- `CommonGeoRenderer.Evergine` implements terrain, GPU aircraft interpolation and instancing, flight labels, trails, aviation lights, and night lighting.
- `CommonGeoRenderer.Wpf` hosts the native Evergine swap chain in a WPF window.
- `CommonGeoRenderer.Benchmark` contains the Japanese integration guide and repeatable renderer validation procedures.

## Integration status

The renderer is integrated in Win_JapanMap behind the `GeoPreview=true` build property. Its live Wide, Detail, and Airport cameras are independently rendered, while aircraft snapshots and frame timing are shared. JapanMap continues to own nationwide GSI terrain and imagery streaming, Esri session management, existing aircraft data feeds and settings. The application-specific adapters are retained in the Win_JapanMap repository.

See [the integration and validation guide](CommonGeoRenderer.Benchmark/README.md).
