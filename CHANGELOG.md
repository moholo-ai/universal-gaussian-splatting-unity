# Changelog

## Unreleased

- Add opt-in per-pixel interleaving with transparent meshes, particle systems and world-space UI.

- Add opt-in position streaming for animated sources with fixed attributes and a full-frame fallback.

## [1.0.0-pre.3] - 2026-12-18

- Refresh the GPU view when a new animation frame reuses textures with a stationary camera.
- Set the render queue offset in Drawing to keep a separate background behind an animated subject.
- Preserve the optional Orbit Dots startup registration in stripped players.
- Offer the Canyon scenes as a separate download with the release.

## [1.0.0-pre.2] - 2026-12-18

- Add plugin API 1, optional streaming URL handlers, shared asset import and plugin diagnostics.
- Include registered formats in the file picker. Provide a separate animated plugin example and starter generator.

## [1.0.0-pre.1] - 2026-12-18

First public Unity 6 preview. The source and samples are available under the MIT License.

- Import single-file splats, open local files or HTTPS URLs, and play numbered sequences.
- Add a splat to the active scene directly from its asset inspector.
- Import experimental .splatv clips and preview their playback controls.
- Switch to per-file importer selection with MOHOLO_OPTIONAL_IMPORTERS.
- Warn about local paths that can break in a build. Clearing the last source closes the preview.
- Protect existing project files during build setup and cleanup.
- Include a 60,000-splat Quick Start prefab and a custom loader example.
