using Sandbox.Npcs;
using Sandbox.Npcs.Layers;

namespace Source1.Bgt;

public sealed class GlueGun : DualFireProjectileWeapon
{
	public override Ray AimRay
	{
		get
		{
			var aim = HasOwner ? Owner.EyeTransform.ForwardRay : base.AimRay;
			return FiringSecondary ? new Ray( aim.Position, new Vector3( -aim.Forward.x, -aim.Forward.y, aim.Forward.z ) ) : aim;
		}
	}

	protected override (Vector3 Origin, Vector3 Velocity) LaunchTransform( Vector3 eye, Vector3 forward, Vector3 inherited, ThrowStyle style )
	{
		// The glue gun adds the shooter's movement over one simulation tick to both launch values.
		var movement = inherited * Scene.FixedDelta;
		return (eye + movement, forward * 1000 + movement);
	}
}

[WeaponProjectile( Projectile.Kinds.BgtGlue, Model = "models/weapons/flare/flare.mdl" )]
public sealed class GlueBlob : Projectile
{
	protected override float Gravity => 400;
	protected override float TraceRadius => 1;
	[Sync( SyncFlags.FromHost )] bool Deployed { get; set; }
	TimeUntil _expires;

	protected override void Hit( SceneTraceResult hit )
	{
		if ( hit.HasTag( "source1_sky" ) ) { GameObject.Destroy(); return; }
		var victim = Character( hit.GameObject );
		if ( victim.IsValid() || (hit.Normal.z >= 0.15f && hit.GameObject?.GetComponentInParent<PropDoor>() is null) )
		{
			Deployed = true;
			_expires = 10;
			Velocity = Vector3.Zero;
			WorldPosition = hit.EndPosition + hit.Normal;
			if ( victim.IsValid() ) Stick( victim );
		}
		else if ( Velocity.LengthSquared < 30 * 30 )
		{
			GameObject.Destroy();
			return;
		}
		else Reflect( hit, 0.6f );
		ShowImpact( hit.GameObject, WeaponEffects.DecalTransform( hit.GameObject, hit.EndPosition, hit.Normal ), Deployed,
			victim.IsValid() ? "gluecharacter" : Deployed ? Game.Random.FromArray( new[] { "glue", "glue2", "glue3" } ) : "smallglue" );
		if ( Deployed && victim.IsValid() ) GameObject.Destroy();
	}

	protected override void OnUpdate()
	{
		if ( !Deployed ) { base.OnUpdate(); return; }
		if ( Visual.IsValid() ) Visual.Enabled = false;
	}

	protected override void OnFixedUpdate()
	{
		if ( !Deployed ) { base.OnFixedUpdate(); return; }
		if ( !Networking.IsHost ) return;
		if ( _expires <= 0 ) { GameObject.Destroy(); return; }
		foreach ( var obj in Scene.FindInPhysics( new Sphere( WorldPosition, 22 ) ) )
		{
			var victim = Character( obj );
			if ( !victim.IsValid() ) continue;
			Stick( victim );
			GameObject.Destroy();
			return;
		}
	}

	static GameObject Character( GameObject obj ) => obj.IsValid()
		? obj.GetComponentInParent<PlayerController>()?.GameObject ?? obj.GetComponentInParent<BaseNpc>()?.GameObject : null;

	void Stick( GameObject victim )
	{
		if ( victim.GetComponent<Character>() is { } character ) character.Restrain( asleep: false );
		else if ( victim.GetComponent<BaseNpc>()?.Movement is NavigationLayer movement ) movement.HoldMovement( 10 );
		OnStuck( victim );
	}

	[Rpc.Broadcast( NetFlags.HostOnly )]
	static void OnStuck( GameObject victim )
	{
		if ( !victim.IsValid() ) return;
		if ( victim.GetComponent<PlayerController>() is { IsProxy: false } )
			victim.GetOrAddComponent<GluedPlayer>().Stick();
		if ( !Application.IsDedicatedServer && Sounds.Sound( "Weapon_GlueGun.Stuck", "bgt" ) is { } sound )
			victim.PlaySound( sound );
	}

	[Rpc.Broadcast( NetFlags.HostOnly )]
	static void ShowImpact( GameObject surface, Transform local, bool deployed, string decal )
	{
		if ( Application.IsDedicatedServer || !surface.IsValid() ) return;
		var impact = surface.WorldTransform.ToWorld( local );
		MountedEffects.Spawn( "glue_impact", impact, "bgt" );
		WeaponEffects.PlaceDecal( GameObject.GetPrefab( $"mount://bgt/decals/bgt_{decal}.prefab" ), surface, local );
		if ( deployed && Sounds.Sound( "Weapon_GlueGun.Impact", "bgt" ) is { } sound )
			Sound.Play( sound, impact.Position );
	}
}

[Hide]
public sealed class GluedPlayer : Component
{
	TimeUntil _expires;
	System.IDisposable _input;
	internal void Stick() => _expires = 10;

	protected override void OnEnabled() => _input = Scene.AddHook( GameObjectSystem.Stage.StartFixedUpdate, 0, LimitMovement,
		nameof( GluedPlayer ), "Limit movement while stuck in glue" );
	protected override void OnDisabled() => _input?.Dispose();

	void LimitMovement()
	{
		if ( _expires <= 0 || IsProxy ) { Destroy(); return; }
		if ( GetComponent<PlayerController>() is not { UseInputControls: true } player ) return;
		bool run = player.RunByDefault != Input.Down( player.AltMoveButton );
		var speed = player.IsDucking ? player.DuckedSpeed : run ? player.RunSpeed : player.WalkSpeed;
		if ( speed > 50 ) Input.AnalogMove = Input.AnalogMove.ClampLength( 50 / speed );
	}

}
