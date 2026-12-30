Replanetizer cutscene export: space_scene2
Duration: 35,70 s, camera 60 fps, actors 30 fps

Actors:
  00  1DEE  Dr. Nefarious  (1071 frames, 85 bones)
  01  1CC0  Lawrence (Musician)  (1071 frames, 81 bones)
  02  1F60  Moby_1F60  (1071 frames, 1 bones)

Unity:
  1. Install a glTF importer: Package Manager > Add package by name > com.unity.cloud.gltfast
  2. Copy this folder AND the "Replanetizer Unity Scripts" folder next to it into your project's Assets
     folder (copy the scripts only once, however many scenes you add; two copies do not compile).
  3. Select scene.json and run Tools > Replanetizer > Build Cutscene Timeline.
  4. Swap an actor: drop your own character (same bone names Skel0, Skel1, ...) under the
     actor's anchor and drag it onto that actor's track in the Timeline. Armors are in skins/.

Warnings:
  Model 1F60 (Moby_1F60) was not found in this or any other level. Only its position is exported.
  No speech_*.xvag found for this scene (they are loose files in the game folder, not in the PSARC).
