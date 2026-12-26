using System;

namespace Respawn;

/// <summary>Places converted mount effects; gameplay damage stays on the owning prefab.</summary>
[Title( "Respawn Mounted Effect" )]
[Category( "Respawn" )]
public sealed class MountedEffect : Component
{
	[Property] public string MountName { get; set; } = "hl2";
	[Property] public string Particle { get; set; }
	[Property] public string Sound { get; set; }

	protected override async void OnStart()
	{
		if ( Application.IsDedicatedServer ) return;
		try
		{
			await Sandbox.Mounting.Directory.Mount( MountName );
			if ( !IsValid ) return;
			MountedEffects.Attach( Particle, GameObject, MountName );
			if ( Sounds.Sound( Sound, MountName ) is { } sound ) GameObject.PlaySound( sound );
		}
		catch ( Exception e ) { Log.Trace( $"Mounted effect '{Particle}': {e.Message}" ); }
	}
}
