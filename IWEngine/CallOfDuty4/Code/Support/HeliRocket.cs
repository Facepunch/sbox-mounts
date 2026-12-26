namespace ModernWarfare;

/// <summary>A rocket from a helicopter. The host moves it and everyone shows it.</summary>
[Hide]
public sealed class HeliRocket : Component
{
	const float Speed = 6000, Radius = 256, MostDamage = 300, LeastDamage = 50, LifeTime = 6;
	const string RocketModel = "projectile_hellfire_missile", Trail = "smoke/smoke_geotrail_hellfire", OtherTrail = "smoke/smoke_geotrail_rpg";

	GameObject _attacker, _heli;
	TimeSince _age = 0;
	bool _done;

	static GameMount Mount => Sandbox.Mounting.Directory.Get( GameMount.Id ) as GameMount;

	internal static void Launch( Scene scene, Vector3 from, Vector3 way, GameObject attacker, GameObject heli, int life )
	{
		var thing = scene.CreateObject( false );
		thing.Name = "Helicopter Rocket";
		thing.NetworkMode = NetworkMode.Object;
		thing.Flags |= GameObjectFlags.NotSaved;
		thing.Tags.Add( "projectile" );
		thing.WorldTransform = new Transform( from, Rotation.LookAt( way ) );
		var rocket = thing.AddComponent<HeliRocket>();
		(rocket._attacker, rocket._heli) = (attacker, heli);
		SupportFire.On( thing, "death_helicopter", life );
		thing.Enabled = true;
		thing.NetworkSpawn();
	}

	protected override void OnStart()
	{
		if ( Application.IsDedicatedServer || Mount is not { } mount ) return;
		EffectSystem.PlayOn( Scene, EffectSystem.Has( Trail ) ? Trail : OtherTrail, () => this.IsValid() ? WorldTransform.WithScale( 1 ) : null );
		_ = Show( mount );
	}

	async Task Show( GameMount mount )
	{
		if ( mount.FindModel( RocketModel ) is { } path && await ModelLoader.LoadPreparedAsync( path ) is { IsValid: true, IsError: false } model && this.IsValid() ) AddComponent<ModelRenderer>().Model = model;
	}

	protected override void OnFixedUpdate()
	{
		if ( IsProxy || _done ) return;
		if ( _age > LifeTime )
		{
			GameObject.Destroy();
			return;
		}
		var hit = Scene.Trace.Ray( WorldPosition, WorldPosition + WorldRotation.Forward * Speed * Time.Delta ).IgnoreGameObjectHierarchy( GameObject ).IgnoreGameObjectHierarchy( _heli ).WithCollisionRules( "bullet" ).WithoutTags( "playercontroller", "trigger", "playerclip", "projectile" ).UseHitboxes().Run();
		WorldPosition = hit.EndPosition;
		if ( !hit.Hit ) return;
		_done = true;
		Burst( hit.HitPosition + hit.Normal * 2, hit.Normal, Ground.Of( hit.Surface ) );
		Blasts.Hurt( Radius, MostDamage, LeastDamage, hit.HitPosition + hit.Normal * 4, GameObject, _attacker, GameObject, float.MaxValue );
		GameObject.Destroy();
	}

	[Rpc.Broadcast( NetFlags.HostOnly )]
	void Burst( Vector3 position, Vector3 normal, string ground )
	{
		if ( Application.IsDedicatedServer || Mount is not { } mount ) return;
		mount.Sounds.PlayAt( mount.Sounds.FirstOf( $"rocket_explode_{ground}", "rocket_explode_default", "grenade_explode_default" ), position );
		EffectSystem.Play( Scene, Ground.EffectOf( mount, Ground.Rocket, ground ), position, normal );
		StrikePlane.Shake( Scene, position, 900 );
	}
}
