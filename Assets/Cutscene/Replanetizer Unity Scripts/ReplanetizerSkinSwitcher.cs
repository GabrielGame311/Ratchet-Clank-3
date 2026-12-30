// Replanetizer cutscene skin switcher (runtime). Swaps between exported Ratchet armors and rebinds
// the Timeline tracks that animated the previous armor to the new one.
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Playables;
using UnityEngine.Timeline;

namespace Replanetizer.Cutscenes
{
    /// <summary>Simple helper to swap between exported Ratchet armors at runtime or from Timeline signals.</summary>
    public class ReplanetizerSkinSwitcher : MonoBehaviour
    {
        public List<GameObject> skins = new List<GameObject>();
        public GameObject current;

        public void SetSkin(int index)
        {
            if (index < 0 || index >= skins.Count) return;
            var next = skins[index];
            if (next == current) return;

            var director = GetComponentInParent<PlayableDirector>();
            if (current != null)
            {
                next.transform.SetParent(current.transform.parent, false);
                if (director != null && director.playableAsset is TimelineAsset tl)
                {
                    var animator = next.GetComponent<Animator>() ?? next.AddComponent<Animator>();
                    var currentAnimator = current.GetComponent<Animator>();
                    foreach (var track in tl.GetOutputTracks())
                        if (director.GetGenericBinding(track) == currentAnimator)
                            director.SetGenericBinding(track, animator);
                }
                current.SetActive(false);
            }
            next.SetActive(true);
            current = next;
        }
    }
}
