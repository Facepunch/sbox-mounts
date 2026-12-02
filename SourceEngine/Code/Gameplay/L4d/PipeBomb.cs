using System;

namespace Source1.L4d;

public sealed class PipeBomb : SurvivorGrenade
{
	internal const string ModelPath = "models/w_models/weapons/w_eq_pipebomb.mdl";
	protected override (string Attachment, string Particle, string Extra, string Loop) HeldEffects( bool firstPerson ) =>
		("fuse", firstPerson ? "weapon_pipebomb_fuse_fp" : "weapon_pipebomb_fuse", null, null);
}

[WeaponProjectile( Projectile.Kinds.L4dPipeBomb, Model = PipeBomb.ModelPath )]
public sealed class PipeBombProjectile : ThrownGrenade, Component.ICollisionListener
{
	protected override float Lifetime => 6;
	protected internal override BlastMode Blast => BlastMode.Traced;
	float _interval = 0.5f;
	TimeUntil _beep;

	protected override void AttachTrail( Vector3 tail )
	{
		MountedEffects.Attach( "weapon_pipebomb_fuse", Renderer.GetAttachmentObject( "fuse" ), MountName );
		MountedEffects.Attach( "weapon_pipebomb_blinking_light", Renderer.GetAttachmentObject( "pipebomb_light" ), MountName );
	}

	protected override void OnFixedUpdate()
	{
		base.OnFixedUpdate();
		if ( !Networking.IsHost || GameObject.IsDestroyed || _beep > 0 ) return;
		Beep();
		_beep = _interval;
		_interval = Math.Max( 0.1f, _interval - 0.025f );
	}

	[Rpc.Broadcast( NetFlags.HostOnly )]
	void Beep()
	{
		if ( !Application.IsDedicatedServer && Sounds.Sound( "PipeBomb.TimerBeep", MountName ) is { } sound )
			Sound.Play( sound, WorldPosition );
	}

	public void OnCollisionStart( Collision collision )
	{
		if ( Networking.IsHost && collision.Contact.Speed.Length > 50 )
			Bounce( collision.Contact.Point );
	}

	[Rpc.Broadcast( NetFlags.HostOnly )]
	void Bounce( Vector3 point )
	{
		if ( !Application.IsDedicatedServer && Sounds.Sound( "PipeBomb.Bounce", MountName ) is { } sound )
			Sound.Play( sound, point );
	}

	protected override void Expire()
	{
		ExplosionEffect.Shake( WorldPosition, 50, 750 );
		PlayBurst();
		ApplyBlast();
		GameObject.Destroy();
	}

	void PlayBurst()
	{
		var ground = Scene.Trace.Ray( WorldPosition, WorldPosition + Vector3.Down * 128 )
			.IgnoreGameObjectHierarchy( GameObject ).WithoutTags( "trigger" ).Run();
		// The stock effect tests water at the downward trace endpoint, even for an airborne bomb above water.
		var point = ground.EndPosition;
		var reach = WorldPosition.z + 512 - point.z;
		var depth = SourceWaterMap.ExplosionDepth( Scene, point, reach, includeSlime: true );
		if ( depth is >= 0 )
		{
			var surface = depth <= reach;
			Burst( WorldPosition, surface ? point + Vector3.Up * depth.Value : point, MountName, "weapon_pipebomb_water", surface );
			return;
		}

		var mount = Sandbox.Mounting.Directory.Get( MountName ) as SourceGameMount;
		var dirt = ground.Hit && mount?.SurfaceGameMaterial( ground.Surface ) is 'D' or 'K' or 'O';
		Burst( WorldPosition, ground.Hit ? point : WorldPosition, MountName, dirt ? "weapon_pipebomb_dirt" : "weapon_pipebomb", false );
	}

	[Rpc.Broadcast( NetFlags.HostOnly )]
	static void Burst( Vector3 origin, Vector3 point, string mount, string particle, bool splash )
	{
		if ( Application.IsDedicatedServer ) return;
		var transform = new Transform( point, Rotation.Identity );
		MountedEffects.Spawn( particle, transform, mount );
		if ( splash ) MountedEffects.Spawn( "weapon_pipebomb_water_splash", transform, mount );
		if ( Sounds.Sound( "BaseGrenade.Explode", mount ) is { } sound ) Sound.Play( sound, origin );
	}
}
