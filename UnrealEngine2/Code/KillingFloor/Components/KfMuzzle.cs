using Sandbox;

namespace UnrealEngine2.KillingFloor.Components;

/// <summary>
/// A weapon model's muzzle: a <see cref="KfBoneSocket"/> on KF's muzzle bone. Shots, projectiles, tracers and the muzzle
/// flash leave from here.
/// </summary>
[Title( "Killing Floor Muzzle" )]
[Category( "Killing Floor" )]
[Icon( "my_location" )]
public sealed class KfMuzzle : KfBoneSocket
{
}
