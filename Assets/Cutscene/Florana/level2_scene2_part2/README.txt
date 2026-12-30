Replanetizer cutscene export: scene2_part2
Duration: 1,17 s, camera 60 fps, actors 30 fps

Actors:
  00  0000  Ratchet  (35 frames, 111 bones)
  01  000A  Clank  (35 frames, 73 bones)
  02  0047  Moby_0047  (35 frames, 10 bones)
  03  16CB  Monkey Qwark  (35 frames, 109 bones)
  04  16BE  Moby_16BE  (35 frames, 93 bones)

Unity:
  1. Install a glTF importer: Package Manager > Add package by name > com.unity.cloud.gltfast
  2. Copy this folder AND the "Replanetizer Unity Scripts" folder next to it into your project's Assets
     folder (copy the scripts only once, however many scenes you add; two copies do not compile).
  3. Select scene.json and run Tools > Replanetizer > Build Cutscene Timeline.
  4. Swap an actor: drop your own character (same bone names Skel0, Skel1, ...) under the
     actor's anchor and drag it onto that actor's track in the Timeline. Armors are in skins/.

Warnings:
  Model 0047 (Moby_0047) was not found in this or any other level. Only its position is exported.
  Model 16BE (Moby_16BE) was not found in this or any other level. Only its position is exported.
  No speech_*.xvag found for this scene (they are loose files in the game folder, not in the PSARC).
