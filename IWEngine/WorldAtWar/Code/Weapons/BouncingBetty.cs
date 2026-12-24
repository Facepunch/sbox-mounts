namespace WorldAtWar;

/// <summary>A mine that waits in the ground until a zombie steps on it, and jumps up before it goes off. The host watches and everyone shows it.</summary>
[Title( "World at War Bouncing Betty" ), Category( "World at War" ), Icon( "sensors" )]
public sealed class BouncingBetty : Component
{
	/// <summary>The numbers of the game's script: when it's live, how near and how high zombies have to be, how long it takes to jump, how far and how fast.</summary>
	const float ArmTime = 2, Reach = 80, ReachHeight = 64, Delay = 0.1f, JumpHeight = 32, JumpTime = 0.2f;
	/// <summary>What the script gives zombies for each round.</summary>
	const float LeastExtra = 100, MostExtra = 200;
	const float MostSelfDamage = 75, EyeDepth = 400, Ahead = 24, ShakeRange = 512;
	internal const string Trail = "weapon/bouncing_betty/fx_betty_trail", Blast = "weapon/bouncing_betty/fx_explosion_betty_generic";

	/// <summary>It was stepped on.</summary>
	[Sync( SyncFlags.FromHost )] public bool Jumps { get; set; }

	GameObject _attacker;
	TimeUntil _armed;
	TimeSince _sinceStep, _sinceJump;
	bool _done, _jumped;
	GameObject _shape;

	static GameMount Mount => Sandbox.Mounting.Directory.Get( GameMount.Id ) as GameMount;
	static GunKind Look => Mount?.GetGun( "mine_bouncing_betty" );

	/// <summary>Put one in front of someone's feet, on the host.</summary>
	internal static void Plant( PlayerController player )
	{
		var scene = player.Scene;
		var eye = player.EyeTransform.Position;
		var way = Rotation.FromYaw( player.EyeAngles.yaw ).Forward;
		SceneTrace Free( SceneTrace trace ) => trace.IgnoreGameObjectHierarchy( player.GameObject ).WithoutTags( "trigger", "playerclip", "npc", "player", "projectile", WarZombie.PassableTag );
		var ahead = Free( scene.Trace.Ray( eye, eye + way * Ahead ).Radius( 4 ) ).Run().EndPosition;
		var floor = Free( scene.Trace.Ray( ahead, ahead + Vector3.Down * EyeDepth ) ).Run();
		bool found = floor.Hit && !floor.StartedSolid;
		var normal = found ? floor.Normal : Vector3.Up;

		var thing = scene.CreateObject( false );
		thing.Name = "Bouncing Betty";
		thing.NetworkMode = NetworkMode.Object;
		thing.Flags |= GameObjectFlags.NotSaved;
		thing.Tags.Add( "projectile" );
		var flat = way - normal * Vector3.Dot( way, normal );
		thing.WorldTransform = new Transform( found ? floor.HitPosition : player.WorldPosition, Rotation.LookAt( flat.IsNearlyZero() ? way : flat.Normal, normal ) );
		var mine = thing.AddComponent<BouncingBetty>();
		mine._attacker = player.GameObject;
		mine._armed = ArmTime;
		thing.Enabled = true;
		thing.NetworkSpawn();
		mine.ShowPlanted( Grenade.GroundOf( floor.Surface ) );
	}

	protected override void OnFixedUpdate()
	{
		if ( IsProxy || _done || Look is not { } look ) return;
		if ( Jumps )
		{
			if ( _sinceStep > Delay + JumpTime ) Explode( look );
			return;
		}
		if ( !_armed || !Scene.GetAllComponents<WarZombie>().Any( IsOn ) ) return;
		Jumps = true;
		_sinceStep = 0;
	}

	bool IsOn( WarZombie zombie )
	{
		var way = zombie.WorldPosition - WorldPosition;
		return zombie.CanSuffer && !zombie.IsRising && way.WithZ( 0 ).Length < Reach && way.z > -ReachHeight && way.z < ReachHeight;
	}

	void Explode( GunKind look )
	{
		_done = true;
		var gun = look.Weapon;
		var top = WorldPosition + Vector3.Up * JumpHeight;
		Blasts.Hurt( gun.ExplosionRadius, gun.ExplosionDamage, gun.ExplosionEdgeDamage, top, GameObject, _attacker, GameObject, MostSelfDamage, Game.Random.Float( LeastExtra, MostExtra ) );
		Burst( top );
		GameObject.Destroy();
	}

	[Rpc.Broadcast( NetFlags.HostOnly )]
	void ShowPlanted( string ground )
	{
		if ( Mount?.Sounds is { } sounds && sounds.FirstOf( $"bbetty_plant_{ground}", "bbetty_plant_default" ) is { } sound ) sounds.PlayAt( sound, WorldPosition );
	}

	[Rpc.Broadcast( NetFlags.HostOnly )]
	void Burst( Vector3 position )
	{
		if ( Application.IsDedicatedServer || Mount is not { } mount || Look is not { } look ) return;
		mount.Sounds.PlayBurst( look.Weapon.ExplosionSound, "default", position );
		if ( EffectSystem.Play( Scene, Blast, position, Vector3.Up ) is null ) BlastEffect.Show( Scene, position, Vector3.Up, null );
		if ( Scene.Camera is { } camera && camera.WorldPosition.Distance( position ) is < ShakeRange and var far ) camera.AddPunch( Angles.Random * 0.02f * (1 - far / ShakeRange), 1, 0.4f );
	}

	protected override void OnStart()
	{
		if ( !Application.IsDedicatedServer && Look is { } look ) _ = Show( look );
	}

	async Task Show( GunKind look )
	{
		if ( Mount?.FindModel( look.Weapon.ProjectileModel ) is not { } path || await ModelLoader.LoadPreparedAsync( path ) is not { IsValid: true, IsError: false } model || !this.IsValid() ) return;
		_shape = new GameObject( GameObject, true, "Shape" );
		_shape.Flags |= GameObjectFlags.NotNetworked | GameObjectFlags.NotSaved;
		_shape.AddComponent<ModelRenderer>().Model = model;
	}

	protected override void OnUpdate()
	{
		if ( Application.IsDedicatedServer || !Jumps ) return;
		if ( !_jumped )
		{
			_jumped = true;
			_sinceJump = 0;
			Mount?.Sounds?.PlayAt( "betty_activated", WorldPosition );
			EffectSystem.PlayOn( Scene, Trail, () => this.IsValid() ? new Transform( WorldPosition + Vector3.Up * Rise, Rotation.LookAt( Vector3.Up ) ) : null );
		}
		if ( _shape.IsValid() ) _shape.WorldPosition = WorldPosition + Vector3.Up * Rise;
	}

	float Rise => JumpHeight * Math.Clamp( (_sinceJump - Delay) / JumpTime, 0, 1 );
}
