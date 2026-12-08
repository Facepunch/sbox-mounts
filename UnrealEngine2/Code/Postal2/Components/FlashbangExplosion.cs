using Sandbox;

namespace UnrealEngine2.Postal2.Weapons;

public sealed class FlashbangExplosion : Explosion
{
	[Property] public Texture Fill { get; set; }
	[Property] public Texture Overlay { get; set; }
	[Property] public string RingPath { get; set; }

	protected override void Apply( RadiusDamage blast )
	{
		base.Apply( blast );
		// Only player exposure is blocked by walls.
		foreach ( var obj in Scene.FindInPhysics( new Sphere( WorldPosition, blast.Radius ) ) )
			obj.GetComponent<Npcs.MountedPawn>()?.BlindedByFlashbang( blast.Attacker );
		foreach ( var player in Scene.GetAllComponents<PlayerController>() )
		{
			if ( !player.Active ) continue;
			var center = player.WorldPosition + Vector3.Up * (player.CurrentHeight * 0.5f);
			if ( center.DistanceSquared( WorldPosition ) > blast.Radius * blast.Radius ) continue;
			var hit = Scene.Trace.Ray( WorldPosition, center ).IgnoreGameObjectHierarchy( GameObject )
				.IgnoreGameObjectHierarchy( player.GameObject ).IgnoreDynamic().WithoutTags( "trigger" ).Run();
			if ( hit.Hit || hit.StartedSolid ) continue;
			using var recipient = Rpc.FilterInclude( player.Network.Owner ?? Connection.Local );
			Blind( player, Fill, Overlay, RingPath );
		}
	}

	[Rpc.Broadcast( NetFlags.HostOnly )]
	static void Blind( PlayerController player, Texture fill, Texture overlay, string ringPath )
	{
		if ( Application.IsDedicatedServer || !player.IsValid() || player.IsProxy || !player.UseCameraControls ) return;
		if ( player.Scene.Camera is { } camera )
			camera.GameObject.GetOrAddComponent<FlashbangVision>().Begin( fill, overlay, SoundFile.Load( ringPath ) );
	}
}
