namespace IWEngine.ModernWarfare2;

/// <summary>A crate with ammunition or a reward in it, for whoever opens it. It kills those that it lands on.</summary>
[Title( "Modern Warfare 2 Care Package" ), Category( "Modern Warfare 2" ), Icon( "inventory_2" )]
public sealed class SupplyCrate : Component
{
	internal const string Ammo = "ammo";
	const float Gravity = 800, Stays = 90, HalfWide = 24, HalfHigh = 16, OwnTime = 0.5f, OtherTime = 3, Size = 20;
	internal const float Reach = 86;

	/// <summary>How often each thing is in one, by the game's own script.</summary>
	static (string What, int Share)[] One => [(Ammo, 17), (Streak.Uav, 17), (Streak.CounterUav, 15), (Match.SentryItem, 12), (Streak.Predator, 12), (Streak.Airstrike, 11), (Streak.Harrier, 7), (Streak.Heli, 7), (Streak.PaveLow, 5), (Streak.Stealth, 5), (Streak.Gunner, 3), (Streak.Gunship, 3), (Streak.Emp, 1)];
	static (string What, int Share)[] Four => [(Ammo, 12), (Streak.Uav, 12), (Streak.CounterUav, 16), (Match.SentryItem, 16), (Streak.Predator, 14), (Streak.Airstrike, 10), (Streak.Harrier, 5), (Streak.Heli, 5), (Streak.PaveLow, 3), (Streak.Stealth, 3), (Streak.Gunner, 2), (Streak.Gunship, 2)];

	[Sync( SyncFlags.FromHost )] public Guid Owner { get; set; }
	[Sync( SyncFlags.FromHost )] public string What { get; set; }
	[Sync( SyncFlags.FromHost )] public bool IsDown { get; set; }
	Vector3 _velocity;
	TimeSince _age = 0;
	string _from;
	bool _gone;

	static GameMount Mount => Sandbox.Mounting.Directory.Get( GameMount.Id ) as GameMount;
	internal static string ModelFor( Guid owner ) => Match.Current?.AreFoes( owner, Match.MyId ) == true ? "com_plasticcase_enemy" : "com_plasticcase_friendly";
	internal float TimeFor( Guid who ) => who == Owner ? OwnTime : OtherTime;
	internal string Icon => What switch { Ammo => "waypoint_ammo_friendly", Match.SentryItem => Streak.Get( Streak.Sentry )?.CrateIcon, _ => Streak.Get( What )?.CrateIcon };
	internal string Title => What switch { Ammo => "Ammo", Match.SentryItem => "Sentry Gun", _ => Streak.Get( What )?.Title ?? "" };

	internal static void Drop( Scene scene, string kind, Guid owner, Vector3 at, Vector3 velocity, float yaw )
	{
		var some = kind == Streak.MegaAirdrop ? Four : One;
		int luck = Game.Random.Int( 1, some.Sum( x => x.Share ) );
		var what = kind == Streak.Sentry ? Match.SentryItem : some.First( x => (luck -= x.Share) <= 0 ).What;
		var thing = scene.CreateObject( false );
		thing.Name = "Care Package";
		thing.NetworkMode = NetworkMode.Object;
		thing.Flags |= GameObjectFlags.NotSaved;
		thing.WorldTransform = new Transform( at, Rotation.FromYaw( yaw ) );
		var box = thing.AddComponent<BoxCollider>();
		(box.Scale, box.Center) = (new Vector3( HalfWide * 2 + 8, HalfWide * 2 - 14, HalfHigh * 2 ), Vector3.Zero);
		var crate = thing.AddComponent<SupplyCrate>();
		(crate.Owner, crate.What, crate._velocity, crate._from) = (owner, what, velocity, kind);
		SupportFire.On( thing, null, kind, -1 );
		thing.Enabled = true;
		thing.NetworkSpawn();
	}

	protected override void OnFixedUpdate()
	{
		if ( IsProxy || _gone ) return;
		if ( _age > Stays )
		{
			GameObject.Destroy();
			return;
		}
		if ( IsDown ) return;
		_velocity += Vector3.Down * Gravity * Time.Delta;
		Crush();
		var hit = Scene.Trace.Box( new Vector3( HalfWide * 2, HalfWide * 1.5f, HalfHigh * 2 ), WorldPosition, WorldPosition + _velocity * Time.Delta ).IgnoreGameObjectHierarchy( GameObject ).IgnoreDynamic().WithoutTags( "trigger", "playerclip", "player", "playercontroller", "projectile", EnemySoldier.PassableTag ).Run();
		WorldPosition = hit.EndPosition;
		if ( !hit.Hit && !hit.StartedSolid ) return;
		if ( hit.Normal.z > 0.5f || hit.StartedSolid || _velocity.Length < 20 )
		{
			if ( _velocity.z < -250 && !hit.StartedSolid )
			{
				Thud();
				_velocity = Vector3.Reflect( _velocity, hit.Normal ) * 0.2f;
				return;
			}
			IsDown = true;
			if ( hit.Hit && !hit.StartedSolid ) WorldRotation = Rotation.FromToRotation( Vector3.Up, hit.Normal ) * WorldRotation;
			Thud();
		}
		else _velocity = Vector3.VectorPlaneProject( _velocity, hit.Normal ) * 0.6f;
	}

	/// <summary>Nobody walks away from that.</summary>
	void Crush()
	{
		if ( _velocity.z > -300 || Match.Current is not { } match ) return;
		foreach ( var (id, at) in match.Seen().ToArray() )
		{
			if ( (at - WorldPosition).WithZ( 0 ).Length > HalfWide + 16 || at.z + 74 < WorldPosition.z - HalfHigh + _velocity.z * Time.Delta || at.z > WorldPosition.z || match.BodyOf( id, true ) is not { } body ) continue;
			var damage = new DamageInfo { Damage = 1000, Attacker = match.BodyOf( Owner ), Weapon = GameObject, Origin = WorldPosition, Position = at + Vector3.Up * 60 };
			damage.Tags.Add( "crush" );
			body.GetComponentInChildren<IDamageable>()?.OnDamage( damage );
		}
	}

	[Rpc.Broadcast( NetFlags.HostOnly )]
	void Thud()
	{
		if ( Application.IsDedicatedServer ) return;
		Mount?.Sounds?.PlayAt( "crate_impact", WorldPosition );
		Effects.Play( Scene, "props/crateexp_dust", WorldPosition + Vector3.Down * HalfHigh, Vector3.Up );
	}

	/// <summary>Someone held the key for long enough, on the host.</summary>
	internal bool Open( Guid who )
	{
		if ( _gone || !IsDown ) return false;
		_gone = true;
		Match.Current?.Opened( who, this, _from );
		GameObject.Destroy();
		return true;
	}

	protected override void OnStart() => _ = SupportCraft.ShowModel( GameObject, ModelFor( Owner ) );
}
