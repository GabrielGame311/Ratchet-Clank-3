Replanetizer cutscene export: scene0_part1
Duration: 27,37 s, camera 60 fps, actors 30 fps

Actors:
  00  0000  Ratchet  (821 frames, 111 bones)
  01  0259  Clank  (821 frames, 33 bones)
  02  025F  Heli-Pack  (821 frames, 36 bones)
  03  1C9C  Wrench  (821 frames, 13 bones)
  04  16CB  Monkey Qwark  (821 frames, 109 bones)
  05  1DE9  Skrunch  (821 frames, 94 bones)
  06  16AD  Nabla Native  (821 frames, 87 bones)
  07  16AD  Nabla Native  (821 frames, 87 bones)
  08  1B7B  Florana Tree Beast Mask  (821 frames, 13 bones)

Unity:
  1. Install a glTF importer: Package Manager > Add package by name > com.unity.cloud.gltfast
  2. Copy this folder AND the "Replanetizer Unity Scripts" folder next to it into your project's Assets
     folder (copy the scripts only once, however many scenes you add; two copies do not compile).
  3. Select scene.json and run Tools > Replanetizer > Build Cutscene Timeline.
  4. Swap an actor: drop your own character (same bone names Skel0, Skel1, ...) under the
     actor's anchor and drag it onto that actor's track in the Timeline. Armors are in skins/.

Warnings:
  No speech_*.xvag found for this scene (they are loose files in the game folder, not in the PSARC).
