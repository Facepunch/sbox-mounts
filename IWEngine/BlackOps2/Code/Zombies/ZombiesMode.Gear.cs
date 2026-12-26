namespace BlackOps2;

// What players build and carry: they put it down in front of them, or hold it up as a shield
public sealed partial class ZombiesMode
{
	internal const string GearKey = "Slot6";
	const float PlaceAhead = 60, PlaceDepth = 90, PlaceRoom = 14, WallReach = 76;
	const float BashReach = 90, BashAngle = 60, BashDamage = 2500, BashTime = 0.7f, BashHit = 0.2f, BashCost = 100;

	/// <summary>What everyone has, whether it's with them or stands somewhere, and what's left of it when they carry it.</summary>
	[Sync( SyncFlags.FromHost )] NetDictionary<Guid, int> OwnGear { get; set; } = new();
	[Sync( SyncFlags.FromHost )] NetDictionary<Guid, float> GearLeft { get; set; } = new();
	/// <summary>Those who hold a shield in front of them.</summary>
	[Sync( SyncFlags.FromHost )] NetDictionary<Guid, bool> Shields { get; set; } = new();

	internal Device GearOf( PlayerController player ) => (Device)OwnGear.GetValueOrDefault( IdOf( player ) );
	/// <summary>They have it with them, so it doesn't stand anywhere.</summary>
	bool Carries( PlayerController player ) => GearLeft.ContainsKey( IdOf( player ) );

	internal static GearLook LookOf( Scene scene, Device gear ) => Get( scene )?.Map?.Looks.GetValueOrDefault( gear );

	void GiveGear( PlayerController player, Device gear )
	{
		var id = IdOf( player );
		foreach ( var old in Contraption.All( Scene ).Where( x => x.Owner == id ).ToArray() ) old.GameObject.Destroy();
		OwnGear[id] = (int)gear;
		GearLeft[id] = Gears.LifeOf( gear );
		Shields.Remove( id );
	}

	/// <summary>It broke.</summary>
	internal void LoseGear( Guid owner, Device gear )
	{
		if ( OwnGear.GetValueOrDefault( owner ) != (int)gear ) return;
		OwnGear.Remove( owner );
		GearLeft.Remove( owner );
		Shields.Remove( owner );
	}

	void ForgetGear()
	{
		foreach ( var thing in Contraption.All( Scene ).ToArray() ) thing.GameObject.Destroy();
		OwnGear.Clear();
		GearLeft.Clear();
		Shields.Clear();
	}

	internal bool CanTakeBack( Contraption thing ) => Me is { } me && thing.Owner == IdOf( me ) && !Carries( me ) && !IsDown( me );

	[Rpc.Host]
	internal static void TakeBack( PlayerController player, Contraption thing )
	{
		if ( Current is not { } mode || !IsFrom( player ) || !thing.IsValid() || IsDown( player ) || thing.Owner != IdOf( player ) || mode.Carries( player ) || thing.WorldPosition.Distance( player.WorldPosition ) > PickUpReach * 1.5f ) return;
		mode.GearLeft[IdOf( player )] = thing.Life;
		thing.GameObject.Destroy();
		using ( Rpc.FilterInclude( player.Network.Owner ?? Connection.Local ) ) HearPickup();
	}

	[Rpc.Host]
	static void PlaceGear( PlayerController player, Vector3 at, Rotation turn )
	{
		if ( Current is not { } mode || !IsFrom( player ) || IsDown( player ) || !mode.Carries( player ) || at.Distance( player.WorldPosition ) > 200 ) return;
		var gear = mode.GearOf( player );
		if ( gear is Device.None or Device.Shield ) return;
		Contraption.Create( mode.Scene, gear, mode.GearLeft[IdOf( player )], IdOf( player ), new Transform( at, turn ) );
		mode.GearLeft.Remove( IdOf( player ) );
	}

	/// <summary>Turbines open the doors around them, which shut again without one.</summary>
	void TendTurbines()
	{
		if ( Map?.Layout is not { } layout ) return;
		foreach ( var door in layout.Barriers.Where( x => x.NeedsTurbine ) )
		{
			bool open = door.Counters.Any( x => Contraption.HasPower( Scene, x ) );
			if ( open == IsOpen( door.Id ) ) continue;
			if ( open ) Opened[door.Id] = true;
			// Not onto someone
			else if ( !Alive( Scene ).Any( x => door.Counters.Any( y => y.Distance( x.WorldPosition ) < 60 ) ) ) Opened.Remove( door.Id );
		}
	}

	internal int PoweredDoorsNear( Vector3 at ) => Map?.Layout.Barriers.Count( x => x.NeedsTurbine && x.Counters.Any( y => y.Distance( at ) < Contraption.PowerReach ) ) ?? 0;

	// The shield

	/// <summary>Whether a shield takes a hit for someone: in front of them while they hold it, and behind them otherwise.</summary>
	bool Covers( PlayerController player, DamageInfo hit )
	{
		var id = IdOf( player );
		if ( OwnGear.GetValueOrDefault( id ) != (int)Device.Shield || !hit.Attacker.IsValid() || hit.Attacker.GetComponentInParent<Zombie>() is not { } zombie ) return false;
		var way = (zombie.WorldPosition - player.WorldPosition).WithZ( 0 ).Normal;
		float facing = way.Dot( Rotation.FromYaw( player.EyeAngles.yaw ).Forward );
		if ( Shields.ContainsKey( id ) ? facing < 0.3f : facing > -0.3f ) return false;
		HearAt( "fly_riotshield_zm_impact_zombies", player.WorldPosition + Vector3.Up * 40 );
		WearShield( player, hit.Damage );
		return true;
	}

	void WearShield( PlayerController player, float amount )
	{
		var id = IdOf( player );
		GearLeft[id] = GearLeft.GetValueOrDefault( id ) - amount;
		if ( GearLeft[id] > 0 ) return;
		LoseGear( id, Device.Shield );
		HearAt( "wpn_riotshield_zm_destroy", player.WorldPosition + Vector3.Up * 40 );
	}

	[Rpc.Host]
	static void RaiseShield( PlayerController player, bool up )
	{
		if ( Current is not { } mode || !IsFrom( player ) || mode.GearOf( player ) != Device.Shield ) return;
		if ( up ) mode.Shields[IdOf( player )] = true;
		else mode.Shields.Remove( IdOf( player ) );
	}

	[Rpc.Host]
	static void Bash( PlayerController player )
	{
		if ( Current is not { } mode || !IsFrom( player ) || IsDown( player ) || !mode.Shields.ContainsKey( IdOf( player ) ) ) return;
		var from = player.EyeTransform.Position;
		var forward = Rotation.FromYaw( player.EyeAngles.yaw ).Forward;
		int hits = 0;
		foreach ( var zombie in Specials.Near( mode.Scene, from + Vector3.Down * 20, BashReach ) )
		{
			if ( Vector3.GetAngle( forward, (zombie.Middle - from).WithZ( 0 ) ) > BashAngle || !Specials.Sees( mode.Scene, from, zombie ) ) continue;
			zombie.Harm( BashDamage, player.GameObject, player.GameObject, player.WorldPosition, Doom.Blown, 22000, GunHit.KnifeTag );
			hits++;
		}
		if ( hits == 0 ) return;
		HearAt( "wpn_riotshield_proj_impact", from + forward * 40 );
		mode.WearShield( player, hits * BashCost );
	}

	// On the computer of whoever has it

	static string ShieldName => GunKind.Shields.FirstOrDefault( x => Current?.ShieldModel is { } model && Mount?.GetBlade( x )?.Weapon.WorldModel == model );
	string ShieldModel => Builds.FirstOrDefault( x => x.Device == Device.Shield )?.Model;

	HandsView _shield;
	bool _bashes, _struck;
	TimeSince _sinceBash, _sinceShield;
	GameObject _ghost;
	Device _ghostOf;
	bool _places, _fits;

	/// <summary>The click that put something down doesn't fire as well.</summary>
	bool _clicks;

	bool HoldsGear => _shield.IsValid() || _places || _clicks;

	/// <summary>Take it out with its key, and use it with the button that shoots.</summary>
	/// <param name="other">They want to do something else.</param>
	void ReadGear( PlayerController me, Gun held, bool down, bool other )
	{
		_clicks &= Input.Down( "attack1" );
		var gear = GearOf( me );
		bool pressed = Input.Pressed( GearKey ), can = gear != Device.None && Carries( me ) && !down;
		if ( _shield.IsValid() )
		{
			ReadShield( me, !can || gear != Device.Shield || pressed || other );
			return;
		}
		_shield = null;
		if ( _places )
		{
			if ( !can || pressed || other || HandsView.IsBusy( me ) ) StopPlacing();
			else ShowPlace( me, gear );
			if ( !_places || !_fits || !Input.Pressed( "attack1" ) ) return;
			PlaceGear( me, _ghost.WorldPosition, _ghost.WorldRotation );
			Mount?.Sounds?.PlayFlat( Mount.Sounds.FirstOf( "zmb_buildable_piece_add" ) );
			StopPlacing();
			_clicks = true;
			return;
		}
		if ( !pressed || !can || other || HandsView.IsBusy( me ) || _throwing is not null || held is { IsKnifing: true } or { IsDiving: true } ) return;
		if ( gear != Device.Shield )
		{
			_places = true;
			ShowPlace( me, gear );
			return;
		}
		if ( Mount?.GetBlade( ShieldName ) is not { } kind || HandsView.Show( me, kind, kind.Clips.ContainsKey( GunAction.Raise ) ? GunAction.Raise : GunAction.FirstRaise, holds: true ) is not { } view ) return;
		held?.MakeWay();
		(_shield, _bashes, _sinceShield) = (view, false, 0);
		RaiseShield( me, true );
	}

	void ReadShield( PlayerController me, bool ends )
	{
		if ( ends )
		{
			HandsView.PutAway();
			_shield = null;
			RaiseShield( me, false );
			return;
		}
		if ( _bashes )
		{
			if ( !_struck && _sinceBash > BashHit )
			{
				_struck = true;
				Bash( me );
			}
			if ( _sinceBash < BashTime ) return;
			_bashes = false;
		}
		if ( _sinceShield < 0.5f ) return;
		_shield.Go( me.GetComponent<SoldierMove>() is { IsSprinting: true } ? GunAction.Sprint : GunAction.Idle, true );
		if ( !Input.Pressed( "attack1" ) && !Input.Pressed( KnifeKey ) ) return;
		(_bashes, _struck, _sinceBash) = (true, false, 0);
		_shield.Go( GunAction.Slash, true );
		Mount?.Sounds?.PlayFlat( Mount.Sounds.FirstOf( "fly_riotshield_zm_swing", "wpn_melee_swing", "fly_knife_swing", "wpn_knife_slash" ) );
	}

	/// <summary>With whatever else they carry in Sandbox.</summary>
	void ReadLooseGear( PlayerController me, Gun held )
	{
		ReadGear( me, held, false, Input.Pressed( LethalKey ) || Input.Pressed( TacticalKey ) || Input.Pressed( MineKey ) || Input.Pressed( "SlotNext" ) || Input.Pressed( "SlotPrev" ) );
		if ( HoldsGear || Carries( me ) ) _borrowed.Add( GearKey );
		if ( HoldsGear ) _borrowed.UnionWith( ["attack1", "attack2", KnifeKey] );
	}

	void StopPlacing()
	{
		_places = false;
		if ( _ghost.IsValid() ) _ghost.Destroy();
		_ghost = null;
	}

	/// <summary>Show where it would go: on the floor, or on a wall for what cuts heads off.</summary>
	void ShowPlace( PlayerController me, Device gear )
	{
		if ( LookOf( Scene, gear ) is not { } look )
		{
			StopPlacing();
			return;
		}
		if ( !_ghost.IsValid() || _ghostOf != gear )
		{
			if ( _ghost.IsValid() ) _ghost.Destroy();
			_ghostOf = gear;
			_ghost = new GameObject( true, "Place" );
			_ghost.Flags |= GameObjectFlags.NotNetworked | GameObjectFlags.NotSaved;
			_ghost.AddComponent<ModelRenderer>().Model = look.Model;
			if ( look.Top is { } top )
			{
				var part = new GameObject( _ghost, true, "Top" ) { LocalPosition = look.Pivot };
				part.AddComponent<ModelRenderer>().Model = top;
			}
		}
		(_ghost.WorldTransform, _fits) = PlaceFor( me, gear, look );
		foreach ( var shape in _ghost.GetComponentsInChildren<ModelRenderer>() ) shape.Tint = _fits ? new Color( 0.5f, 1, 0.5f, 0.6f ) : new Color( 1, 0.3f, 0.3f, 0.6f );
	}

	(Transform, bool) PlaceFor( PlayerController me, Device gear, GearLook look )
	{
		SceneTrace Free( SceneTrace trace ) => trace.IgnoreGameObjectHierarchy( me.GameObject ).WithoutTags( "trigger", "playerclip", "npc", "player", "projectile", Zombie.PassableTag );
		var eye = me.EyeTransform.Position;
		var turn = Rotation.FromYaw( me.EyeAngles.yaw );
		if ( gear == Device.Drone ) return (new Transform( eye + turn.Forward * 50 + Vector3.Up * 10, turn ), true);
		if ( gear == Device.Chopper && Free( Scene.Trace.Ray( eye, eye + me.EyeTransform.Forward * WallReach ) ).Run() is { Hit: true } wall && MathF.Abs( wall.Normal.z ) < 0.3f )
			return (new Transform( wall.HitPosition, Rotation.LookAt( wall.Normal.WithZ( 0 ) ) ), true);
		var ahead = Free( Scene.Trace.Ray( eye, eye + turn.Forward * PlaceAhead ).Radius( 6 ) ).Run().EndPosition;
		var floor = Free( Scene.Trace.Ray( ahead, ahead + Vector3.Down * (PlaceDepth + 40) ) ).Run();
		if ( !floor.Hit || floor.StartedSolid ) return (new Transform( ahead + Vector3.Down * 60, turn ), false);
		// It leans with the floor
		var flat = turn.Forward - floor.Normal * Vector3.Dot( turn.Forward, floor.Normal );
		bool fits = floor.Normal.z > 0.75f && MathF.Abs( floor.HitPosition.z - me.WorldPosition.z ) < 50
			&& !Free( Scene.Trace.Sphere( PlaceRoom, floor.HitPosition + Vector3.Up * 26, floor.HitPosition + Vector3.Up * 40 ) ).Run().Hit;
		return (new Transform( floor.HitPosition, Rotation.LookAt( flat.Normal, floor.Normal ) ), fits);
	}

	readonly Dictionary<Guid, (GameObject Thing, bool Up)> _worn = [];

	/// <summary>Everyone else sees the shield on their arm or their back.</summary>
	void ShowShields()
	{
		if ( Application.IsDedicatedServer ) return;
		foreach ( var player in Alive( Scene ) )
		{
			var id = IdOf( player );
			bool has = OwnGear.GetValueOrDefault( id ) == (int)Device.Shield, up = Shields.ContainsKey( id );
			if ( _worn.TryGetValue( id, out var worn ) && (!has || worn.Up != up || !worn.Thing.IsValid()) )
			{
				if ( worn.Thing.IsValid() ) worn.Thing.Destroy();
				_worn.Remove( id );
			}
			if ( !has || ShieldModel is not { } name ) continue;
			if ( !_worn.TryGetValue( id, out worn ) )
			{
				var thing = new GameObject( true, "Shield" );
				thing.Flags |= GameObjectFlags.NotNetworked | GameObjectFlags.NotSaved;
				_worn[id] = worn = (thing, up);
				_ = Wear( thing, Mount?.FindModel( name ) );
			}
			var renderer = worn.Thing.GetComponent<ModelRenderer>();
			if ( !renderer.IsValid() ) continue;
			renderer.RenderType = !player.IsProxy && !player.ThirdPerson ? ModelRenderer.ShadowRenderType.ShadowsOnly : ModelRenderer.ShadowRenderType.On;
			var turn = Rotation.FromYaw( player.EyeAngles.yaw );
			worn.Thing.WorldTransform = new Transform( player.WorldPosition + turn.Forward * (up ? 20 : -12) + Vector3.Up * player.CurrentHeight * 0.55f, turn * Rotation.FromYaw( up ? 0 : 180 ) );
		}
		foreach ( var (id, worn) in _worn.Where( x => Alive( Scene ).All( y => IdOf( y ) != x.Key ) ).ToArray() )
		{
			if ( worn.Thing.IsValid() ) worn.Thing.Destroy();
			_worn.Remove( id );
		}
	}

	static async Task Wear( GameObject thing, string path )
	{
		if ( path is null || await ModelLoader.LoadPreparedAsync( path ) is not { IsValid: true, IsError: false } model || !thing.IsValid() ) return;
		thing.AddComponent<ModelRenderer>().Model = model;
	}


	/// <summary>What they carry, what's left of it and what to press for it.</summary>
	void DrawGear( Painter hud, GameMount mount, PlayerController me, float right, float bottom, float unit )
	{
		if ( GearOf( me ) is not (not Device.None and var gear) || !GearLeft.TryGetValue( IdOf( me ), out float left ) ) return;
		float share = Math.Clamp( left / Gears.LifeOf( gear ), 0, 1 ), y = bottom - 178 * unit;
		var key = Input.GetButtonOrigin( GearKey )?.ToUpperInvariant() ?? "6";
		Write( hud, mount, $"[{key}] {Gears.TitleOf( gear )}", right, y, 22 * unit, HoldsGear ? KeyColor : Color.White, 1 );
		var bar = new Rect( right - 90 * unit, y + 14 * unit, 90 * unit, 4 * unit );
		Shade( hud, bar, Color.Black.WithAlpha( 0.6f ) );
		Shade( hud, bar with { Left = bar.Right - bar.Width * share }, Color.Lerp( new Color( 0.8f, 0.1f, 0.05f ), Color.White, share ) );
	}
}
