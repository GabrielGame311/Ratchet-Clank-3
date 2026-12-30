Replanetizer cutscene export: scene3
Duration: 29,20 s, camera 60 fps, actors 30 fps

Actors:
  00  0000  Ratchet  (876 frames, 111 bones)
  01  000A  Clank  (876 frames, 73 bones)
  02  15A6  Galactic Ranger  (876 frames, 52 bones)
  03  0FA0  Television  (876 frames, 3 bones)
  04  16FD  Galactic President  (876 frames, 93 bones)

Unity:
  1. Install a glTF importer: Package Manager > Add package by name > com.unity.cloud.gltfast
  2. Copy this folder AND the "Replanetizer Unity Scripts" folder next to it into your project's Assets
     folder (copy the scripts only once, however many scenes you add; two copies do not compile).
  3. Select scene.json and run Tools > Replanetizer > Build Cutscene Timeline.
  4. Swap an actor: drop your own character (same bone names Skel0, Skel1, ...) under the
     actor's anchor and drag it onto that actor's track in the Timeline. Armors are in skins/.

Warnings:
  No speech_*.xvag found for this scene (they are loose files in the game folder, not in the PSARC).
