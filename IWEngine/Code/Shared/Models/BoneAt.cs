namespace IWEngine;

/// <summary>A bone of a model at rest, whichever way the game writes that down.</summary>
/// <param name="Parent">The number of the bone it hangs from, which comes before it, or -1.</param>
/// <param name="Place">From the model, not from its parent.</param>
readonly record struct BoneAt( string Name, int Parent, Transform Place );
