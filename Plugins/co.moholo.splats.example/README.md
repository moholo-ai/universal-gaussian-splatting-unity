# Orbit Dots

Install Moholo Universal Splatting **1.0.0-pre.3** as a direct project dependency. In Unity Package Manager, install this package from disk by selecting its `package.json`. Leave both dependencies installed.

1. Create `Assets/demo.orbitdots` as plain UTF-8 without a byte order mark. Put `ORBIT 512` on the first line. Make sure the filename ends in `.orbitdots`.
2. Select the file in the Project window and click **Add to Active Scene**.
3. Use a camera at `(0, 0, -5)` facing positive Z with a 45° vertical field of view. Press Play.

Expect a rippling ring, 512 points and 120 frames at 30 FPS. The component's **Diagnostics** group lists **Orbit Dots** and its version. Valid counts range from 1 to 8192. Keep the file under 65 bytes. The animation is generated locally.

[Build your own reader](https://github.com/moholo-ai/universal-gaussian-splatting-unity/blob/main/docs/FORMAT-TUTORIAL.md) · [Plugin API](https://github.com/moholo-ai/universal-gaussian-splatting-unity/blob/main/docs/PLUGINS.md)
