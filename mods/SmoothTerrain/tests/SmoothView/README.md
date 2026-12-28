# SmoothView

Draws pictures of land with layers and cliff pieces, without the game. Plants and snow are left out.

1. On a test server with SmoothTest: `/st dump <x> <z> <blocks> <name>` writes `SmoothDump/<name>.bin` in the data folder.
2. `VS_TEXTURES=<game>/assets/survival/textures/block python3 scene.py <name>.bin land.scn`
3. `gcc -O3 -march=native -ffast-math -fopenmp render.c -o render -lm`
4. `./render land.scn out.ppm <width> <height> <eye x y z> <target x y z> <field of view> <sun x y z>`

x and z count from the corner of the dump, y from its lowest layer.
