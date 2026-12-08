using Sandbox;

namespace UnrealEngine2.Postal2.Weapons;

internal sealed class GrenadePrefab( string mesh, float scale, float radius, Grenade.FlightSettings flight, float fuse, string effect, string pickupAmmo,
	string bounceSound, string puff, float minimumBounceSpeed, bool explodeOnTouch, string flightEffect, string flightSound, float matchFuse ) : Base.WorldModelPrefab( $"models/{mesh}.vmdl", null, new Transform( Vector3.Zero, Rotation.Identity, scale ) )
{
	public (int Health, float Mass)? Frag { get; init; }
	public float? BreakSpeed { get; init; }

	protected override void Configure( GameObject root, ModelRenderer renderer )
	{
		root.NetworkMode = NetworkMode.Object;
		root.Tags.Add( "projectile" );
		root.AddComponent<SphereCollider>().Radius = radius;
		var body = root.AddComponent<Rigidbody>();
		body.EnhancedCcd = true;
		body.EnableImpactDamage = false;
		Grenade grenade;
		if ( Frag is { } frag )
		{
			var projectile = root.AddComponent<FragGrenade>();
			projectile.Health = frag.Health;
			body.MassOverride = frag.Mass;
			grenade = projectile;
		}
		else grenade = root.AddComponent<Grenade>();
		if ( flightEffect is not null )
		{
			var wick = GameObject.GetPrefab( $"mount://{Host.Ident}/{flightEffect}" ).Clone( Transform.Zero, root );
			wick.NetworkMode = NetworkMode.Snapshot;
			wick.Enabled = flight.Armed || BreakSpeed.HasValue;
			if ( flightSound is not null )
				wick.AddComponent<SoundPointComponent>().SoundEvent = GameResource.Load<SoundEvent>( $"mount://{Host.Ident}/{flightSound}" );
			grenade.Wick = wick;
		}
		grenade.WallBreakSpeed = BreakSpeed ?? -1;
		grenade.MatchFuse = matchFuse;
		grenade.Flight = flight;
		grenade.Fuse = fuse;
		grenade.ExplodeOnTouch = explodeOnTouch;
		grenade.BounceSound = SoundFile.Load( $"mount://{Host.Ident}/sounds/{bounceSound}.vsnd" );
		grenade.ImpactPuff = GameObject.GetPrefab( $"mount://{Host.Ident}/{puff}" );
		grenade.MinimumBounceSpeed = minimumBounceSpeed;
		if ( pickupAmmo is not null ) grenade.PickupAmmo = GameResource.Load<BaseAmmoResource>( $"mount://{Host.Ident}/{pickupAmmo}" );
		grenade.ExplosionPrefab = GameObject.GetPrefab( $"mount://{Host.Ident}/effects/{effect}.prefab" );
	}
}
