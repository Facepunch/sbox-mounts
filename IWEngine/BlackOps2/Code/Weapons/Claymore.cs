namespace BlackOps2;

/// <summary>A mine that stands where someone put it, until a zombie walks in front of it. The host watches and everyone shows it.</summary>
[Title( "Black Ops II Claymore" ), Category( "Black Ops II" ), Icon( "sensors" )]
public sealed class Claymore : Component, IShop
{
	/// <summary>The game's own numbers: how near zombies have to be, how far in front, how far to the side, and how long it takes then.</summary>
	const float Reach = 96, LeastAhead = 20, ReachHeight = 32, Delay = 0.4f;
	static float LeastFacing => MathF.Cos( 70 * MathF.PI / 180 );
	/// <summary>Every player can have this many at once. One more goes off right away.</summary>
	const int Most = 12;
	const float MostSelfDamage = 75, BlastHeight = 8, EyeDepth = 400, Ahead = 24;
	const string Alert = "wpn_claymore_alert";
	static Vector3 Lens => new( 1.6f, 0, 8.64f );

	[Sync( SyncFlags.FromHost )] public Guid Owner { get; set; }

	GameObject _attacker;
	string _ground = "default";
	TimeUntil? _fuse;
	bool _done;

	static GameMount Mount => Sandbox.Mounting.Directory.Get( GameMount.Id ) as GameMount;
	static GunKind Look => Mount?.GetBlade( Throwables.NameOf( Throwable.Claymore ) );

	/// <summary>Put one in front of someone's feet, on the host.</summary>
	/// <returns>False when there's no ground.</returns>
	internal static bool Plant( PlayerController player, Guid owner )
	{
		var scene = player.Scene;
		var eye = player.EyeTransform.Position;
		var way = Rotation.FromYaw( player.EyeAngles.yaw ).Forward;
		SceneTrace Free( SceneTrace trace ) => trace.IgnoreGameObjectHierarchy( player.GameObject ).WithoutTags( "trigger", "playerclip", "npc", "player", "projectile", Zombie.PassableTag );
		var ahead = Free( scene.Trace.Ray( eye, eye + way * Ahead ).Radius( 4 ) ).Run().EndPosition;
		var floor = Free( scene.Trace.Ray( ahead, ahead + Vector3.Down * EyeDepth ) ).Run();
		if ( !floor.Hit || floor.StartedSolid ) return false;

		var others = scene.GetAllComponents<Claymore>().Count( x => x.Owner == owner );
		var thing = scene.CreateObject( false );
		thing.Name = "Claymore";
		thing.NetworkMode = NetworkMode.Object;
		thing.Flags |= GameObjectFlags.NotSaved;
		thing.Tags.Add( "projectile" );
		var flat = way - floor.Normal * Vector3.Dot( way, floor.Normal );
		thing.WorldTransform = new Transform( floor.HitPosition, Rotation.LookAt( flat.IsNearlyZero() ? way : flat.Normal, floor.Normal ) );
		var mine = thing.AddComponent<Claymore>();
		(mine.Owner, mine._attacker, mine._ground) = (owner, player.GameObject, Grenade.GroundOf( floor.Surface ));
		if ( others >= Most ) mine._fuse = 0.1f;
		thing.Enabled = true;
		thing.NetworkSpawn();
		return true;
	}

	/// <summary>Take away all of someone's, or everyone's.</summary>
	internal static void Clear( Scene scene, Guid? owner = null )
	{
		foreach ( var mine in scene.GetAllComponents<Claymore>().ToArray() )
			if ( owner is null || mine.Owner == owner ) mine.GameObject.Destroy();
	}

	protected override void OnFixedUpdate()
	{
		if ( IsProxy || _done ) return;
		if ( _fuse is { } fuse )
		{
			if ( fuse && Look is { } look ) Explode( look );
			return;
		}
		if ( !Scene.GetAllComponents<Zombie>().Any( Sees ) ) return;
		_fuse = Delay;
		Warn();
	}

	bool Sees( Zombie zombie )
	{
		var way = zombie.WorldPosition + Vector3.Up * ReachHeight - WorldPosition;
		if ( zombie.IsDying || way.WithZ( 0 ).Length > Reach || MathF.Abs( way.z - ReachHeight ) > Reach ) return false;
		if ( Vector3.Dot( way, WorldRotation.Forward ) < LeastAhead || Vector3.Dot( way.Normal, WorldRotation.Forward ) < LeastFacing ) return false;
		return !Scene.Trace.Ray( WorldTransform.PointToWorld( Lens ), zombie.WorldPosition + Vector3.Up * ReachHeight ).IgnoreDynamic().IgnoreKeyframed().IgnoreGameObjectHierarchy( zombie.GameObject ).WithoutTags( "trigger", "playerclip", "player", "npc" ).Run().Hit;
	}

	void Explode( GunKind look )
	{
		_done = true;
		var gun = look.Weapon;
		Blasts.Hurt( gun.ExplosionRadius, gun.ExplosionDamage, gun.ExplosionEdgeDamage, WorldPosition + WorldRotation.Up * BlastHeight, GameObject, _attacker, GameObject, MostSelfDamage );
		Burst( WorldPosition, WorldRotation.Up, _ground );
		GameObject.Destroy();
	}

	[Rpc.Broadcast( NetFlags.HostOnly )]
	void Warn()
	{
		if ( Mount?.Sounds is { } sounds && sounds.FirstOf( Alert, "wpn_semtex_alert" ) is { } sound ) sounds.PlayAt( sound, WorldPosition );
	}

	[Rpc.Broadcast( NetFlags.HostOnly )]
	void Burst( Vector3 position, Vector3 normal, string ground )
	{
		if ( Look is { } look ) Grenade.ShowBlast( Scene, look, position, normal, ground );
	}

	protected override void OnStart()
	{
		if ( Application.IsDedicatedServer || Look is not { } look ) return;
		EffectSystem.PlayOn( Scene, look.Weapon.TrailEffect, () => this.IsValid() ? WorldTransform.WithScale( 1 ).ToWorld( new Transform( Lens ) ) : null );
		_ = Show( look );
	}

	async Task Show( GunKind look )
	{
		if ( Mount?.FindModel( look.Weapon.ProjectileModel ) is not { } path || await ModelLoader.LoadPreparedAsync( path ) is not { IsValid: true, IsError: false } model || !this.IsValid() ) return;
		var place = new GameObject( GameObject, true, "Shape" );
		place.Flags |= GameObjectFlags.NotNetworked | GameObjectFlags.NotSaved;
		place.AddComponent<ModelRenderer>().Model = model;
	}

	// Whoever put it there can have it back

	IEnumerable<Vector3> IShop.Counters => ZombiesMode.Current?.CanTakeBack( this ) == true ? [WorldPosition] : [];
	string IShop.Verb => "to";
	(string, int, string)? IShop.Offer( PlayerController player ) => ("pick up the Claymore", 0, null);
	void IShop.Buy( PlayerController player ) => ZombiesMode.TakeBack( player, this );
	internal bool IsLive => !_done && _fuse is null;
}
