using UnityEngine;

namespace RatchetImport
{
    /// <summary>
    /// Holds the animation clips of one cutscene exported by the Moby Importer. Only there so
    /// that Unity stores them in its compact binary format: as text, one scene takes
    /// hundreds of megabytes. Lives outside the Editor folder so builds know the type.
    /// </summary>
    [PreferBinarySerialization]
    public sealed class RCClipLibrary : ScriptableObject
    {
    }
}
