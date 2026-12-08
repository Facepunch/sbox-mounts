namespace Doom;

/// <summary>
/// A teleport destination thing (type 14). Its object is tagged <c>teleport.{tag}</c> with the tag of
/// the sector it stands in, which is how teleport lines find it.
/// </summary>
[Title( "Teleport Destination" )]
[Category( "Doom" )]
[Icon( "place" )]
public sealed class TeleportDestination : Component
{
	/// <summary>The object tag for destinations in sectors with this tag.</summary>
	public static string TagFor( int sectorTag ) => $"teleport.{sectorTag}";

	internal static readonly ThingType Fog = new( -18, "teleport_fog", ThingCategory.Effect, "TFOG", "ABABCDEFGHIJ", 6, Flags: ThingTypeFlags.Bright );

	[Property, Hide] public string FogPath { get; set; }
	[Property, Hide] public float FogOffset { get; set; }
	[Property, Hide] public SoundEvent TeleportSound { get; set; }

	internal void PlayEffects( Vector3 departure ) =>
		PlayEffects( departure, WorldPosition + WorldRotation.Forward * FogOffset, FogPath, TeleportSound );

	[Rpc.Broadcast( NetFlags.HostOnly )]
	private static void PlayEffects( Vector3 departure, Vector3 arrival, string fogPath, SoundEvent sound )
	{
		if ( Application.IsHeadless ) return;

		var fog = fogPath is null ? null : GameObject.GetPrefab( fogPath );
		Spawn( departure );
		Spawn( arrival );

		void Spawn( Vector3 position )
		{
			if ( fog.IsValid() ) fog.Clone( position ).NetworkMode = NetworkMode.Never;
			if ( sound is not null ) Sound.Play( sound, position );
		}
	}

	internal static bool Clear( GameObject actor, BBox bounds, bool telefrag )
	{
		foreach ( var victim in actor.Scene.FindInPhysics( bounds ).Select( o => o.GetComponentInParent<IDamageable>() ).OfType<IDamageable>().Distinct().ToArray() )
		{
			if ( victim is not Component target || !target.IsValid() || target.GameObject == actor || victim.Health <= 0 ) continue;
			if ( !telefrag ) return false;
			victim.OnDamage( new DamageInfo { Damage = 10000, Attacker = actor, Weapon = actor, Position = bounds.Center } );
		}
		return true;
	}
}
