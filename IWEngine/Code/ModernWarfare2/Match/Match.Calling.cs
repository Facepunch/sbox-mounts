using static IWEngine.HudBrush;

namespace IWEngine.ModernWarfare2;

// How a player calls for a reward: with something in the hands, by a place on the map, or by looking where to put it
public sealed partial class Match
{
	/// <summary>What the player is about to use, and since when.</summary>
	string _calling;
	/// <summary>Taking the key away from Sandbox makes it look pressed again for as long as it's held.</summary>
	const float KeyGap = 0.15f;
	RealTimeSince _sinceKey = 10;
	RealTimeSince _sinceCalling;
	bool _placed;
	const float CallLimit = 4;
	/// <summary>The gun that they want to put down, before it's there.</summary>
	SkinnedModelRenderer _ghost;
	string _ghostModel;
	const float PlaceReach = 72, PlaceDrop = 48, PlaceSlope = 0.8f;

	internal bool IsPlacing { get; private set; }

	void ReadSupport( PlayerController me )
	{
		bool calls = Input.Pressed( SupportKey ) && _sinceKey > KeyGap;
		if ( Input.Down( SupportKey ) ) _sinceKey = 0;
		// The press that put the gun down doesn't shoot as well
		if ( _placed && (_placed = Input.Down( "attack1" )) ) Input.SetAction( "attack1", false );
		if ( IsPlacing )
		{
			PlaceSentry( me, calls );
			return;
		}
		if ( _calling is not null && _sinceCalling > CallLimit && !IsAt( Page.Strike ) ) _calling = null;
		if ( !calls || Phase != MatchPhase.Play || SupportOf( MyId ).FirstOrDefault() is not { } id || _remote.IsValid() || IsMenuOpen || IsInLobby ) return;
		var kind = Bare( id );
		if ( RefusalOf( MyId, kind ) is { } refusal )
		{
			if ( refusal != "" ) _messages.Add( (refusal, Color.White, 0) );
			return;
		}
		if ( kind == SentryItem )
		{
			_calling = id;
			IsPlacing = true;
			return;
		}
		// Whoever has it in their hands already puts it away
		if ( BagOf( me )?.ActiveItem is Throwable { IsDevice: true } or Throwable { IsMarker: true } )
		{
			_calling = null;
			if ( (_current.IsValid() ? _current : _before) is { IsValid: true } back ) BagOf( me ).Switch( back );
			return;
		}
		(_calling, _sinceCalling) = (id, 0);
		if ( Streak.Get( kind )?.Weapon is { } device && Mount?.GetGun( device ) is not null ) AskDevice( device );
		else UseDevice();
	}

	/// <summary>Give someone what they call with.</summary>
	[Rpc.Host]
	static void AskDevice( string name )
	{
		var who = Rpc.Caller?.Id ?? MyId;
		if ( Current is not { Phase: MatchPhase.Play } match || match.PlayerOf( who ) is not { } player || BagOf( player ) is not { } bag || match.SupportOf( who ).All( x => Streak.Get( Bare( x ) )?.Weapon != name ) ) return;
		var item = bag.Items.OfType<Held>().FirstOrDefault( x => x.GunName == name ) ?? Give( player, name, DeviceSlot );
		if ( item is null ) return;
		if ( item.PrimaryAmmoType is { } ammo ) bag.SetAmmo( ammo, 1 );
		// It's one more thing that the match gave them
		if ( match._entries.TryGetValue( who, out var entry ) && !entry.Given.Contains( item ) ) entry.Given = [.. entry.Given, item];
		bag.Switch( item );
	}
	const int DeviceSlot = 5;

	/// <summary>The button is pressed, or the lid is up.</summary>
	internal void UseDevice()
	{
		if ( _calling is not { } id || Me is not { } me ) return;
		if ( Bare( id ) is Streak.Airstrike or Streak.Stealth or Streak.Harrier && Map?.Corners is not null )
		{
			_strikeAt = null;
			Go( Page.Strike );
			return;
		}
		_calling = null;
		AskFor( id, me.WorldPosition, me.EyeAngles.yaw );
	}

	/// <summary>The gun comes back once a call is made.</summary>
	internal void TakeBack( Held from )
	{
		if ( from.Owner is not { } player || BagOf( player ) is not { } bag ) return;
		if ( _current.IsValid() && _current != from && _current.Owner == player ) bag.Switch( _current );
		else if ( bag.Items.OfType<Gun>().OrderBy( x => x.Slot ).FirstOrDefault() is { } gun ) bag.Switch( gun );
	}

	/// <summary>Someone puts a light where they want to start again, on the host.</summary>
	internal void PutMark( PlayerController player )
	{
		var id = IdOf( player );
		if ( Phase == MatchPhase.Play && _entries.TryGetValue( id, out var entry ) ) entry.Start = Marker.Put( Scene, id, player.WorldPosition, player.EyeAngles.yaw );
	}

	/// <summary>Whoever threw a knife walks over it.</summary>
	internal bool TakeKnife( GameObject owner, Vector3 at, float reach )
	{
		if ( PlayerFrom( owner ) is not { } player || player.WorldPosition.Distance( at ) > reach || Mount?.GetGun( GunKind.ThrowingKnife ) is null || BagOf( player ) is not { } bag ) return false;
		var knife = bag.Items.OfType<Held>().FirstOrDefault( x => x.GunName == GunKind.ThrowingKnife ) ?? (Phase == MatchPhase.Off ? null : Give( player, GunKind.ThrowingKnife, GrenadeSlot ));
		if ( knife?.PrimaryAmmoType is not { } ammo ) return false;
		bag.SetAmmo( ammo, Phase == MatchPhase.Off ? bag.GetAmmo( ammo ) + 1 : 1 );
		return true;
	}

	/// <summary>Whether what's in the hands is still needed.</summary>
	internal bool NeedsDevice => _calling is not null || _remote.IsValid();

	// Where the bombs fall

	/// <summary>The place that was picked, while the player turns the arrow.</summary>
	Vector3? _strikeAt;
	float _strikeYaw;

	bool CanAimStrike => Phase == MatchPhase.Play && _calling is not null && !IsEmped( MyId ) && Me is { } me && Sandbox.Npcs.BaseNpc.IsLiveTarget( me.GameObject ) && !IsDown( me );

	/// <summary>The map as big as it fits, with north at the top.</summary>
	(Rect Frame, Vector3 NorthWest, Vector3 SouthEast)? StrikeMap
	{
		get
		{
			if ( Map is not { Corners: { } corners } map ) return null;
			var turn = Rotation.FromYaw( map.North ).Inverse;
			var (nw, se) = (turn * corners.NorthWest, turn * corners.SouthEast);
			float wide = MathF.Max( 1, nw.y - se.y ), high = MathF.Max( 1, nw.x - se.x ), scale = 380 * Unit / MathF.Max( wide, high );
			return (new Rect( Screen.Width / 2 - wide * scale / 2, 52 * Unit + (380 * Unit - high * scale) / 2, wide * scale, high * scale ), nw, se);
		}
	}

	void PickStrike( Vector2 mouse )
	{
		if ( StrikeMap is not { } map || Me is not { } me ) return;
		if ( _strikeAt is null )
		{
			if ( !map.Frame.IsInside( mouse ) ) return;
			var share = (mouse - map.Frame.Position) / map.Frame.Size;
			_strikeAt = (Rotation.FromYaw( Map.North ) * new Vector3( MathX.Lerp( map.NorthWest.x, map.SouthEast.x, share.y ), MathX.Lerp( map.NorthWest.y, map.SouthEast.y, share.x ), 0 )).WithZ( me.WorldPosition.z );
			Mount?.Sounds?.PlayFlat( PickSound );
			return;
		}
		var (id, at) = (_calling, _strikeAt.Value);
		_calling = null;
		CloseMenu();
		AskFor( id, at, _strikeYaw );
	}

	void DrawStrikeMap( Painter hud, GameMount mount )
	{
		if ( StrikeMap is not { } map || _calling is not { } id ) return;
		Shade( hud, new Rect( 0, 0, Screen.Width, Screen.Height ), Color.Black.WithAlpha( 0.55f ) );
		WriteBig( hud, mount, TitleOfSupport( Bare( id ) ), Screen.Width / 2, 30 * Unit, TitleSize * Unit, Color.White, 0.5f );
		DrawWholeMap( hud, map );
		var spot = Mouse.Position;
		if ( _strikeAt is { } at )
		{
			spot = SpotOn( map, at );
			var way = Mouse.Position - spot;
			// Up on the map is north, and angles go the other way around
			if ( way.Length > 4 ) _strikeYaw = Map.North - MathF.Atan2( way.x, -way.y ).RadianToDegree();
			using var _ = hud.Scope();
			hud.Translate( spot );
			hud.Rotate( Map.North - _strikeYaw );
			hud.Fill = MenuGold.WithAlpha( 0.9f );
			Shade( hud, new Rect( -1.5f * Unit, -70 * Unit, 3 * Unit, 140 * Unit ), MenuGold.WithAlpha( 0.8f ) );
			hud.Triangle( new Vector2( 0, -86 * Unit ), new Vector2( -8 * Unit, -68 * Unit ), new Vector2( 8 * Unit, -68 * Unit ) );
		}
		float half = 22 * Unit;
		Picture( hud, "map_artillery_selector", new Rect( spot.x - half, spot.y - half, half * 2, half * 2 ), Color.White );
		Write( hud, mount, _strikeAt is null ? "Click where the bombs should fall.  Esc cancels" : "Click to choose which way the planes fly.  Esc cancels", Screen.Width / 2, 452 * Unit, SmallSize * Unit, Dim, 0.5f );
	}

	Vector2 SpotOn( (Rect Frame, Vector3 NorthWest, Vector3 SouthEast) map, Vector3 at )
	{
		var place = Rotation.FromYaw( Map.North ).Inverse * at;
		return map.Frame.Position + new Vector2( (map.NorthWest.y - place.y) / (map.NorthWest.y - map.SouthEast.y), (map.NorthWest.x - place.x) / (map.NorthWest.x - map.SouthEast.x) ) * map.Frame.Size;
	}

	/// <summary>All of the map with north up, and everyone that the player knows of.</summary>
	void DrawWholeMap( Painter hud, (Rect Frame, Vector3 NorthWest, Vector3 SouthEast) map )
	{
		if ( MapKind.Find( Map.Map ) is not { } kind ) return;
		Shade( hud, map.Frame, Color.Black.WithAlpha( 0.5f ) );
		// The picture itself is mostly clear
		Shade( hud, map.Frame.Grow( 4 * Unit ), new Color( 0.07f, 0.1f, 0.09f, 0.94f ) );
		Picture( hud, $"compass_map_{kind.Zone}", map.Frame, Color.White );
		float north = Map.North;
		static void arrow( Painter hud, string picture, Vector2 spot, float turned, float size )
		{
			using var _ = hud.Scope();
			hud.Translate( spot );
			hud.Rotate( turned );
			Picture( hud, picture, new Rect( -size / 2, -size / 2, size, size ), Color.White );
		}
		foreach ( var (thing, id, at, looks) in Everybody() )
			if ( id != MyId && (!AreFoes( id, MyId ) || IsPinged( thing ) || _swept.TryGetValue( id, out var seen ) && seen.Since < SweepTime) ) arrow( hud, AreFoes( id, MyId ) ? "compassping_enemy" : "compassping_friendly_mp", SpotOn( map, at ), north - looks, 12 * Unit );
		if ( Me is { } me ) arrow( hud, "compassping_player", SpotOn( map, me.WorldPosition ), north - me.EyeAngles.yaw, 14 * Unit );
	}

	/// <summary>Planes on their way to a place, all from the same side.</summary>
	bool Strike( string kind, Guid who, Vector3 at, float yaw, int life )
	{
		if ( !_strikeOver ) return false;
		var down = Scene.Trace.Ray( at.WithZ( at.z + 3000 ), at.WithZ( at.z - 6000 ) ).WithTag( MapFiller.LevelTag ).Run();
		if ( down.Hit ) at = down.HitPosition;
		var way = Rotation.FromYaw( yaw ).Forward;
		bool axis = TeamOf( who ) == Team.Axis, stealth = kind == Streak.Stealth;
		float high = Map?.Sky?.StrikeHigh is { } marked ? MathF.Max( marked - at.z, StrikePlane.Height ) : stealth ? StrikePlane.StealthHeight : StrikePlane.Height, half = StrikePlane.HalfWayOf( kind ), wait = stealth ? 0.5f : 1;
		int planes = stealth ? 1 : kind == Streak.Harrier ? 2 : 3;
		for ( int i = 0; i < planes; i++ )
		{
			var lift = Vector3.Up * (high + (stealth ? 0 : Game.Random.Float( i == 0 ? 500 : 200 )));
			FlyPlane( kind, axis, who, at - way * half + lift + Vector3.Random.WithZ( 0 ) * 100, at + way * half + lift + Vector3.Random.WithZ( 0 ) * 150, wait, life );
			wait += Game.Random.Float( 1.5f, 2.5f );
		}
		if ( kind == Streak.Harrier ) HarrierJet.Call( Scene, who, axis, at, way, Map?.Sky?.StrikeHigh, wait, life );
		_strikeOver = wait + 4;
		return true;
	}

	[Rpc.Broadcast( NetFlags.HostOnly )]
	static void FlyPlane( string kind, bool axis, Guid who, Vector3 from, Vector3 to, float wait, int life )
	{
		if ( Current is { } match ) StrikePlane.Fly( match.Scene, kind, axis, from, to, wait, Networking.IsHost ? match.BodyOf( who ) : null, life );
	}

	// Where a sentry gun goes

	void PlaceSentry( PlayerController me, bool stops )
	{
		if ( Phase != MatchPhase.Play || _calling is not { } id || IsDown( me ) || IsMenuOpen || !Sandbox.Npcs.BaseNpc.IsLiveTarget( me.GameObject ) )
		{
			StopPlacing();
			return;
		}
		var spot = SpotFor( me );
		ShowGhost( spot is not null, spot ?? me.WorldPosition + Rotation.FromYaw( me.EyeAngles.yaw ).Forward * PlaceReach, me.EyeAngles.yaw );
		if ( stops || Input.Pressed( "attack2" ) ) StopPlacing();
		else if ( Input.Pressed( "attack1" ) && spot is { } at )
		{
			AskFor( id, at, me.EyeAngles.yaw );
			StopPlacing();
			_placed = true;
		}
		Input.SetAction( "attack1", false );
		Input.SetAction( "attack2", false );
	}

	/// <summary>Flat ground in front of someone with nothing in the way.</summary>
	Vector3? SpotFor( PlayerController me )
	{
		var way = Rotation.FromYaw( me.EyeAngles.yaw ).Forward;
		var ahead = Scene.Trace.Ray( me.WorldPosition + Vector3.Up * 40, me.WorldPosition + Vector3.Up * 40 + way * PlaceReach ).Radius( 12 ).IgnoreGameObjectHierarchy( me.GameObject ).WithoutTags( "trigger" ).Run();
		if ( ahead.Hit ) return null;
		var ground = Scene.Trace.Ray( ahead.EndPosition, ahead.EndPosition + Vector3.Down * (40 + PlaceDrop) ).IgnoreGameObjectHierarchy( me.GameObject ).WithoutTags( "trigger", "playerclip" ).Run();
		return ground.Hit && !ground.StartedSolid && ground.Normal.z > PlaceSlope ? ground.HitPosition : null;
	}

	void ShowGhost( bool fits, Vector3 at, float yaw )
	{
		if ( !_ghost.IsValid() )
		{
			var thing = Scene.CreateObject( true );
			thing.Name = "Sentry Gun";
			thing.Flags |= GameObjectFlags.NotNetworked | GameObjectFlags.NotSaved;
			(_ghost, _ghostModel) = (thing.AddComponent<SkinnedModelRenderer>( false ), null);
		}
		_ghost.WorldTransform = new Transform( at, Rotation.FromYaw( yaw ) );
		var model = fits ? "sentry_minigun_obj" : "sentry_minigun_obj_red";
		if ( _ghostModel == model ) return;
		_ghostModel = model;
		_ = load( _ghost, model );

		static async Task load( SkinnedModelRenderer on, string name )
		{
			if ( Mount?.FindModel( name ) is not { } path || await PreparedModel.LoadAsync( path ) is not { IsValid: true, IsError: false } model || !on.IsValid() ) return;
			on.Model = model;
			on.Enabled = true;
		}
	}

	void StopPlacing()
	{
		(IsPlacing, _calling) = (false, null);
		if ( _ghost.IsValid() ) _ghost.GameObject.Destroy();
		_ghost = null;
	}
}
