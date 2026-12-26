<!-- kind: feature -->
<!-- files: src/Layers.cs, src/ImageryScaling.cs, src/MainForm.cs, src/Settings.cs, settings.example.ini, tests/ReleaseCheck/ImageryScalingChecks.cs, tests/ReleaseCheck/Program.cs -->
- **Map imagery scaling.** Settings > Map imagery scaling shows the names and details on tile maps smaller or larger, as in ATAK: 1/4x, 1/2x, 1x, 2x or 4x.
- Names on the imagery no longer shrink as you zoom in: a map tile is never drawn smaller than it was made, unless you pick 1/2x or 1/4x. At half zoom steps the picture is a little softer for it.
