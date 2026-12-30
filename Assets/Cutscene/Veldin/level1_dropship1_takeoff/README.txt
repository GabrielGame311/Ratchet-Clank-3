Replanetizer cutscene export: dropship1_takeoff
Duration: 8,53 s, camera 60 fps, actors 30 fps

Actors:

Unity:
  1. Install a glTF importer: Package Manager > Add package by name > com.unity.cloud.gltfast
  2. Copy this folder AND the "Replanetizer Unity Scripts" folder next to it into your project's Assets
     folder (copy the scripts only once, however many scenes you add; two copies do not compile).
  3. Select scene.json and run Tools > Replanetizer > Build Cutscene Timeline.
  4. Swap an actor: drop your own character (same bone names Skel0, Skel1, ...) under the
     actor's anchor and drag it onto that actor's track in the Timeline. Armors are in skins/.
