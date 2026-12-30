Replanetizer cutscene export: scene1_part2
Duration: 11,63 s, camera 60 fps, actors 30 fps

Actors:
  00  0000  Ratchet  (349 frames, 111 bones)
  01  000A  Clank  (349 frames, 72 bones)
  02  1963  Skidd McMarx  (349 frames, 98 bones)

Unity:
  1. Install a glTF importer: Package Manager > Add package by name > com.unity.cloud.gltfast
  2. Copy this folder AND the "Replanetizer Unity Scripts" folder next to it into your project's Assets
     folder (copy the scripts only once, however many scenes you add; two copies do not compile).
  3. Select scene.json and run Tools > Replanetizer > Build Cutscene Timeline.
  4. Swap an actor: drop your own character (same bone names Skel0, Skel1, ...) under the
     actor's anchor and drag it onto that actor's track in the Timeline. Armors are in skins/.

Warnings:
  Clank: model has 73 bones, scene animates 72 (closest variant found).
  Skidd McMarx: model has 94 bones, scene animates 98 (closest variant found).
  No speech_*.xvag found for this scene (they are loose files in the game folder, not in the PSARC).
