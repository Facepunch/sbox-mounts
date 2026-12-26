namespace BlackOps2;

public enum LeftoverKind { Ammo, Points, Stink, Grave }

/// <summary>
/// Something only a perk makes use of: what zombies leave for those with Vulture Aid, or someone's things under a
/// tombstone. Others don't see it.
/// </summary>
[Hide]
public sealed class Leftover : Component
{
	const float Reach = 45, StinkReach = 70, GraveReach = 60, Height = 14, TurnSpeed = 90;
	const float DropTime = 16, BlinkTime = 4, GraveTime = 90, PuffTime = 0.25f;
	const string StinkEffect = "maps/zombie/fx_zm_vulture_perk_stink", GlowEffect = "misc/fx_zombie_powerup_vulture", GraveEffect = "misc/fx_zombie_powerup_on";

	[Property] public LeftoverKind Kind { get => (LeftoverKind)SentKind; set => SentKind = (int)value; }
	// Only the engine's own types can be sent to other players
	[Sync( SyncFlags.FromHost )] int SentKind { get; set; }
	/// <summary>Whose things these are.</summary>
	[Property, Sync( SyncFlags.FromHost )] public Guid OwnerId { get; set; }
	/// <summary>Seconds until it's gone.</summary>
	[Property, Sync( SyncFlags.FromHost )] public float Left { get; set; }

	GameObject _visual;
	SoundHandle _hum;
	bool _smells;
	TimeUntil _nextPuff = 0;

	static GameMount Mount => Sandbox.Mounting.Directory.Get( GameMount.Id ) as GameMount;
	string ModelName => Kind switch { LeftoverKind.Ammo => "p6_zm_perk_vulture_ammo", LeftoverKind.Points => "p6_zm_perk_vulture_points", LeftoverKind.Grave => "ch_tombstone1", _ => null };

	internal static void Place( Scene scene, Vector3 position, LeftoverKind kind, Guid owner )
	{
		var thing = scene.CreateObject();
		thing.Name = kind.ToString();
		thing.Flags |= GameObjectFlags.NotSaved;
		thing.WorldPosition = position + Vector3.Up * (kind == LeftoverKind.Stink ? 0 : Height);
		var leftover = thing.AddComponent<Leftover>();
		(leftover.Kind, leftover.OwnerId, leftover.Left) = (kind, owner, kind == LeftoverKind.Grave ? GraveTime : DropTime);
		thing.NetworkSpawn();
	}

	bool IsFor( PlayerController player ) => player.IsValid() && (Kind == LeftoverKind.Grave ? player.Network.OwnerId == OwnerId : ZombiesMode.Has( player, Perk.Vulture ));

	internal bool Reaches( PlayerController player ) => player.WorldPosition.Distance( WorldPosition.WithZ( WorldPosition.z - (Kind == LeftoverKind.Stink ? 0 : Height) ) ) < Kind switch { LeftoverKind.Stink => StinkReach, LeftoverKind.Grave => GraveReach, _ => Reach };

	protected override void OnUpdate()
	{
		if ( !Application.IsDedicatedServer ) Show();
		if ( Networking.IsHost ) Tend();
	}

	void Tend()
	{
		// It waits for someone who can't come yet
		if ( Kind == LeftoverKind.Grave && (ZombiesMode.Alive( Scene ).FirstOrDefault( IsFor ) is not { } owner || ZombiesMode.IsDown( owner )) ) return;
		Left -= Time.Delta;
		if ( Left <= 0 )
		{
			if ( Kind == LeftoverKind.Grave ) Say( "zmb_tombstone_timer_out" );
			GameObject.Destroy();
			return;
		}
		if ( Kind == LeftoverKind.Stink ) return;
		foreach ( var player in ZombiesMode.Alive( Scene ).Where( x => IsFor( x ) && Reaches( x ) && !ZombiesMode.IsDown( x ) ).ToArray() )
		{
			if ( ZombiesMode.Current?.TakeLeftover( player, this ) != true ) continue;
			Say( Kind switch { LeftoverKind.Ammo => "zmb_vulture_drop_pickup_ammo", LeftoverKind.Points => "zmb_vulture_drop_pickup_money", _ => "zmb_tombstone_grab" } );
			GameObject.Destroy();
			return;
		}
	}

	[Rpc.Broadcast( NetFlags.HostOnly )]
	void Say( string sound )
	{
		if ( IsFor( Mine ) || Kind == LeftoverKind.Grave ) Mount?.Sounds?.PlayAt( sound, WorldPosition );
	}

	PlayerController Mine => Scene.GetAllComponents<PlayerController>().FirstOrDefault( x => !x.IsProxy );

	void Show()
	{
		var me = Mine;
		bool shows = IsFor( me ) || Kind == LeftoverKind.Grave;
		if ( !shows )
		{
			if ( _visual.IsValid() ) Hide();
			return;
		}
		if ( !_visual.IsValid() ) Appear();
		if ( Kind == LeftoverKind.Stink )
		{
			bool smells = IsFor( me ) && Reaches( me );
			if ( smells && !_smells ) Mount?.Sounds?.PlayFlat( "zmb_vulture_stink_player_start" );
			_smells = smells;
			// One puff only lasts a moment
			if ( _nextPuff )
			{
				EffectSystem.Play( Scene, StinkEffect, WorldPosition, Vector3.Up );
				_nextPuff = PuffTime;
			}
			return;
		}
		_visual.LocalRotation = Rotation.FromYaw( Time.Now * TurnSpeed );
		_visual.LocalPosition = Vector3.Up * MathF.Sin( Time.Now * 3 ) * 2;
		// Blinks before it goes away
		if ( _visual.GetComponent<ModelRenderer>( true ) is { Model: not null } shape ) shape.Enabled = Left > BlinkTime || Left * 4 % 1 < 0.6f;
	}

	void Appear()
	{
		_visual = new GameObject( GameObject, true, "Shape" );
		_visual.Flags |= GameObjectFlags.NotNetworked | GameObjectFlags.NotSaved;
		var visual = _visual;
		// The effect ends together with what it's for
		if ( Kind != LeftoverKind.Stink ) EffectSystem.PlayOn( Scene, Kind == LeftoverKind.Grave ? GraveEffect : GlowEffect, () => visual.IsValid() ? new Transform( WorldPosition, Rotation.LookAt( Vector3.Up ) ) : null );
		Mount?.Sounds?.PlayAt( Kind == LeftoverKind.Grave ? "zmb_tombstone_spawn" : "zmb_vulture_drop_spawn", WorldPosition );
		_hum = Mount?.Sounds?.Play( Kind switch { LeftoverKind.Stink => "zmb_vulture_stink_loop", LeftoverKind.Grave => "zmb_tombstone_looper", _ => "zmb_vulture_drop_loop" }, GameObject, Vector3.Zero );
		if ( ModelName is not null ) _ = Shape( visual );
	}

	async Task Shape( GameObject visual )
	{
		if ( Mount?.FindModel( ModelName ) is not { } path ) return;
		var model = await ModelLoader.LoadPreparedAsync( path );
		if ( visual.IsValid() && model.IsValid() && !model.IsError ) visual.AddComponent<ModelRenderer>().Model = model;
	}

	void Hide()
	{
		_visual?.Destroy();
		_visual = null;
		_hum?.Stop( 0.2f );
		_hum = null;
	}

	protected override void OnDestroy() => Hide();
}
