# Orbit Dots

Install Universal Gaussian Splatting 1.0.0-pre.2 first, then install this package.
Create a plain text file named `Assets/demo.orbitdots` with one line containing
`ORBIT 512`. Drag the imported asset into the scene and press Play with a camera
at (0, 0, -5) facing along positive Z. You should see a rippling ring.

The inspector's Diagnostics group shows **Orbit Dots** and the plugin version.
The example supports 1 to 8192 points and generates four seconds of animation
at 30 frames per second. No native library or network access is required.
