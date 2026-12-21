using System;
using Sandbox.Animation;

namespace Respawn;

/// <summary>Names the third-person holds a mount supplies for the player animator's hold_pose slot.</summary>
[AttributeUsage( AttributeTargets.Class, Inherited = false )]
public sealed class WeaponHoldPoseAttribute( params string[] names ) : Attribute
{
	internal IReadOnlyList<string> Names => names;
}

/// <summary>Builds a named hold on first load. Host is the mount that owns the graph.</summary>
public abstract class WeaponHoldPoseBuilder<TMount> : ResourceLoader<TMount> where TMount : RespawnGameMount
{
	protected abstract Graph Build( string hold );
	protected sealed override object Load() => Build( Name );
}
