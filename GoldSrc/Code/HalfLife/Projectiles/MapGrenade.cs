using GoldSrc.Maps;

namespace GoldSrc.HalfLife;

/// <summary>A BSP-placed grenade has bounce physics. Only grenades launched by a weapon get a fuse or touch action.</summary>
[Hide]
public sealed class MapGrenade : MapEntity
{
	[Property] public Vector3 InitialVelocity { get; set; }
	[Property] public Vector3 InitialSpin { get; set; }

	internal static MapGrenade Create( HalfLifeMount mount, GameObject go, Bsp.Entity entity )
	{
		if ( mount.FindMountPath( "models/grenade.mdl" ) is {} path )
			go.AddComponent<ModelRenderer>().Model = Model.Load( $"mount://{mount.Ident}/{path}.vmdl" );

		var collider = go.AddComponent<SphereCollider>();
		// GoldSrc traces a point. Give the physics body a small, nonzero collision shape.
		collider.Radius = 0.5f;
		collider.Elasticity = (1 - entity.GetFloat( "friction" )).Clamp( 0, 1 );
		var body = go.AddComponent<Rigidbody>();
		var gravity = entity.GetFloat( "gravity" );
		body.GravityScale = gravity == 0 ? 1 : gravity;
		body.EnhancedCcd = true;
		body.EnableImpactDamage = false;
		body.RigidbodyFlags |= RigidbodyFlags.DisableCollisionSounds;

		var grenade = go.AddComponent<MapGrenade>();
		grenade.InitialVelocity = entity.GetVector3( "velocity" );
		var spin = entity.GetVector3( "avelocity" );
		grenade.InitialSpin = new Vector3( spin.z, spin.x, spin.y ) * System.MathF.PI / 180;
		return grenade;
	}

	protected override void OnStart()
	{
		if ( !Networking.IsHost || GetComponent<Rigidbody>() is not {} body ) return;
		body.Velocity = InitialVelocity;
		body.AngularVelocity = InitialSpin;
	}
}
