namespace IWEngine.CallOfDuty;

/// <summary>Takes the keys of a player who sits in a vehicle, and shows them what the original does.</summary>
[Hide]
public sealed class VehicleSystem : GameObjectSystem<VehicleSystem>
{
	const float SendEvery = 0.04f, ScreenHeight = 480, HintTime = 6;

	/// <summary>Where the player of this computer sits, or null.</summary>
	internal static VehicleSeat Mine => Current?._seat is { IsValid: true } seat ? seat : null;

	VehicleSeat _seat;
	PlayerController _me;
	bool _wasThirdPerson;
	RealTimeUntil _send = 0;
	RealTimeSince _sinceIn = 100;

	public VehicleSystem( Scene scene ) : base( scene )
	{
		// After the menus, which hold the keys, and before the rules of a match take some away
		Listen( Stage.StartUpdate, -1001, Read, "Call of Duty vehicles" );
		Listen( Stage.FinishFixedUpdate, 1, MakeWay, "Call of Duty vehicles" );
		Listen( Stage.FinishUpdate, 100, HidePeople, "Call of Duty vehicles" );
		Listen( Stage.PrepareRender, 1, Draw, "Call of Duty vehicles" );
	}

	void MakeWay()
	{
		if ( Scene.IsEditor || Application.IsDedicatedServer || !_me.IsValid() || _me.IsProxy || _seat.IsValid() ) return;
		foreach ( var vehicle in Scene.GetAllComponents<Vehicle>() )
			if ( vehicle.WorldPosition.Distance( _me.WorldPosition ) < 300 ) vehicle.PushAside( _me.GameObject );
	}

	void Read()
	{
		if ( Scene.IsEditor || Application.IsDedicatedServer ) return;
		if ( !_me.IsValid() || _me.IsProxy ) _me = Scene.GetAllComponents<PlayerController>().FirstOrDefault( x => !x.IsProxy );
		var seat = Vehicle.SeatOf( _me );
		if ( seat != _seat ) Change( seat );
		// Weapons that come later, such as those for a new round, would stay in hand
		TendWeapons();
		if ( !_seat.IsValid() || _seat.Vehicle is not { IsWreck: false } vehicle || Input.Suppressed ) return;
		// The key for that also changes how players see themselves
		if ( Input.Pressed( "View" ) ) vehicle.LooksOut = !vehicle.LooksOut;
		_me.ThirdPerson = !vehicle.LooksOut && _seat.Kind != SeatKind.Gunner;
		for ( int i = 0; i < vehicle.Seats.Length; i++ )
			if ( Input.Pressed( $"Slot{i + 1}" ) && i != _seat.Number ) vehicle.Enter( _me, i );
		// Only told once when nothing is held any more, as others can also get lost
		if ( !_send ) return;
		_send = SendEvery;
		var move = Input.AnalogMove;
		vehicle.Wish( _seat.Number, new Vector2( move.x, move.y ), PointedAt( vehicle ), Input.Down( "attack1" ), Input.Down( "attack2" ) );
	}

	/// <summary>What was in the player's hands before they got in.</summary>
	BaseInventoryItem _held;

	/// <summary>Nothing is in the hands of who sits, and what was there comes back after that.</summary>
	void TendWeapons()
	{
		if ( !_me.IsValid() || _me.GetComponent<BaseInventoryComponent>() is not { } bag ) return;
		bool holds = bag.ActiveItem.IsValid();
		if ( _seat.IsValid() )
		{
			if ( holds ) bag.ForceHolster();
			_sinceSeat = 0;
			return;
		}
		// Sandbox does that too, but forgets it when someone changes seats
		if ( !holds && _held.IsValid() && _sinceSeat > 0.3f && _sinceSeat < 1 && bag.Items.Contains( _held ) ) bag.Switch( _held );
		if ( holds || _sinceSeat > 1 ) _held = bag.ActiveItem;
	}
	TimeSince _sinceSeat = 10;

	/// <summary>What of people isn't drawn as they're inside of a tank.</summary>
	readonly HashSet<ModelRenderer> _hidden = [];

	/// <summary>Nobody sticks out of the roof.</summary>
	void HidePeople()
	{
		if ( Application.IsDedicatedServer ) return;
		var inside = new HashSet<ModelRenderer>();
		foreach ( var seat in Scene.GetAllComponents<VehicleSeat>() )
			if ( seat.IsOccupied && Vehicle.Hides( seat ) && seat.Person is { } person )
				foreach ( var part in person.GetComponentsInChildren<ModelRenderer>() ) inside.Add( part );
		foreach ( var part in _hidden )
			if ( !inside.Contains( part ) && part.IsValid() && part.SceneObject.IsValid() ) part.SceneObject.RenderingEnabled = true;
		_hidden.Clear();
		foreach ( var part in inside )
		{
			if ( !part.SceneObject.IsValid() ) continue;
			part.SceneObject.RenderingEnabled = false;
			_hidden.Add( part );
		}
	}

	/// <summary>How long ago this player got out. The key for that also gets people in.</summary>
	internal static RealTimeSince SinceOut => Current?._sinceOut ?? 100;
	RealTimeSince _sinceOut = 100;

	void Change( VehicleSeat seat )
	{
		if ( !_seat.IsValid() && seat.IsValid() && _me.IsValid() ) _wasThirdPerson = _me.ThirdPerson;
		bool first = !_seat.IsValid() || seat.IsValid() && seat.Vehicle != _seat.Vehicle;
		_seat = seat;
		if ( seat.IsValid() )
		{
			_sinceIn = 0;
			if ( first ) seat.Vehicle.LooksOut = false;
		}
		else
		{
			_sinceOut = 0;
			if ( _me.IsValid() ) _me.ThirdPerson = _wasThirdPerson;
		}
	}

	/// <summary>What's in the middle of the screen.</summary>
	Vector3 PointedAt( Vehicle vehicle )
	{
		if ( !Scene.Camera.IsValid() ) return vehicle.WorldPosition + vehicle.WorldRotation.Forward * 1000;
		var (from, way) = (Scene.Camera.WorldPosition, _me.EyeAngles.ToRotation().Forward);
		// Nothing that's between the camera and the vehicle
		float past = MathF.Max( 0, Vector3.Dot( vehicle.WorldPosition + Vector3.Up * 100 - from, way ) );
		var hit = Scene.Trace.Ray( from + way * past, from + way * 12000 ).IgnoreGameObjectHierarchy( vehicle.GameObject ).IgnoreGameObjectHierarchy( _me.GameObject ).WithoutTags( "trigger", "playercontroller", MapFiller.ClipTag, "projectile" ).Run();
		return hit.EndPosition;
	}

	static float Unit => Screen.Height / ScreenHeight;
	static float FromRight( float x ) => Screen.Width - (640 - x) * Unit;

	/// <summary>In a match of the original there is nothing else that tells what the key would do.</summary>
	void DrawHint()
	{
		if ( !Match.IsRunning || !Match.ClassicHud || Match.HidesScreen || Mine.IsValid() || !_me.IsValid() || !Scene.Camera.IsValid() || _me.Hovered?.GetComponentInParent<Vehicle>() is not { Kind: { IsMounted: true } kind } vehicle || !vehicle.IsOfferedTo( _me ) ) return;
		if ( Sandbox.Mounting.Directory.Get( GameMount.Id ) is not GameMount { IsMounted: true } mount ) return;
		var key = Match.HasKeys ? Match.UseKeyName : Input.GetButtonOrigin( "use" )?.ToUpperInvariant() ?? "E";
		using var hud = Scene.Camera.BeginHud();
		Match.WriteLine( hud, mount, (Match.Text( kind.File.Hint ) is { Length: > 0 } text ? text : "Press [%s] to use the MG42").Replace( "%s", key ), Screen.Width / 2, 345 * Unit, 13 * Unit, Color.White );
	}

	void Draw()
	{
		DrawHint();
		if ( Mine is not { Vehicle: { IsWreck: false, Kind: { } kind } vehicle } seat || !Scene.Camera.IsValid() || Match.HidesScreen ) return;
		if ( Sandbox.Mounting.Directory.Get( GameMount.Id ) is not GameMount { IsMounted: true } mount ) return;
		using var hud = Scene.Camera.BeginHud();
		float unit = Unit;
		var middle = Screen.Size / 2;
		// A cross in the middle for where to aim, and a ring for where the gun got to
		if ( seat.Kind != SeatKind.Passenger && (seat.Kind == SeatKind.Gunner ? kind.TopGun : kind.MainGun) is not null )
		{
			if ( kind.IsMounted && HudPicture.Load( kind.TopGun["reticleCenter"] ) is { IsValid: true } cross )
			{
				float size = kind.TopGun.Number( "reticleCenterSize", 32 ) * unit;
				hud.Texture( cross, new Rect( middle.x - size / 2, middle.y - size / 2, size, size ), Color.White );
			}
			else Cross( hud, middle, unit );
			if ( vehicle.AimOf( seat.Kind ) is { } at && Vector3.Dot( at - Scene.Camera.WorldPosition, Scene.Camera.WorldRotation.Forward ) > 10 )
			{
				var spot = seat.Kind == SeatKind.Gunner ? middle : Scene.Camera.PointToScreenPixels( at );
				if ( seat.Kind == SeatKind.Driver )
				{
					float left = vehicle.Loading.Left;
					float size = 64 * unit;
					Spot( hud, spot, unit );
					// The original shows a whole ring after a shot, which goes away piece by piece in the last two seconds
					for ( int part = 1; part <= 4 && left > 0; part++ )
						if ( left > (part - 1) * 0.5f && HudPicture.Load( $"gfx/hud/tank_reticle{part * 25}" ) is { IsValid: true } ring ) hud.Texture( ring, new Rect( middle.x - size / 2, middle.y - size / 2, size, size ), Color.White.WithAlpha( Math.Clamp( (left - (part - 1) * 0.5f) * 2, 0, 1 ) ) );
				}
			}
		}
		float health = Math.Clamp( vehicle.Health / vehicle.MaxHealth, 0, 1 );
		if ( !kind.IsFixed )
		{
			Picture( hud, kind.IsTank ? "gfx/hud/hud@littletank" : "gfx/hud/hud@littlejeep", new Rect( FromRight( 486 ), 444 * unit, 14 * unit, 12 * unit ), Color.White );
			Picture( hud, "gfx/hud/hud@health_back", new Rect( FromRight( 501 ), 445 * unit, 130 * unit, 10 * unit ), Color.White );
			Picture( hud, "gfx/hud/hud@health_bar", new Rect( FromRight( 502 ), 446 * unit, 128 * health * unit, 8 * unit ), Color.Lerp( new( 0.8f, 0.05f, 0 ), new( 0.35f, 0.45f, 0.25f ), health ) );
		}
		if ( vehicle.HeatOf( seat.Kind ) is > 0.01f and var heat && seat.Kind != SeatKind.Passenger )
			hud.Texture( Texture.White, new Rect( FromRight( 502 ), 438 * unit, 128 * MathF.Min( 1, heat ) * unit, 4 * unit ), Color.Lerp( Color.White, Color.Red, heat ) );
		if ( vehicle.TakenOver > 0 && seat.Kind == SeatKind.Driver ) Match.DrawWork( hud, mount, Match.Text( "GMI_MP_TANK_CAPTURING" ) is { Length: > 0 } text ? text : "Capturing vehicle", vehicle.TakenOver );
		if ( _sinceIn < HintTime )
		{
			float seen = MathF.Min( 1, HintTime - _sinceIn );
			var other = seat.Kind == SeatKind.Driver && kind.SideGun is not null ? "  Right click: machine gun" : seat.Kind == SeatKind.Driver && kind.File.Steers ? "  Right click: horn" : "";
			var seats = vehicle.Seats.Length > 1 ? $"  {string.Join( ", ", Enumerable.Range( 1, vehicle.Seats.Length ) )}: change seats" : "";
			var view = seat.Kind == SeatKind.Gunner ? "" : $"  {Input.GetButtonOrigin( "View" )?.ToUpperInvariant() ?? "B"}: {(kind.MainGun is null || seat.Kind == SeatKind.Passenger ? "view" : "gun sight")}";
			var leaves = Match.HasKeys ? Match.UseKeyName : Input.GetButtonOrigin( "use" )?.ToUpperInvariant() ?? "E";
			Match.WriteLine( hud, mount, $"{leaves}: get out{seats}{view}{other}", Screen.Width / 2, 400 * unit, 12 * unit, Color.White.WithAlpha( seen ) );
		}
	}

	/// <summary>Where the gun points, which takes a while to get to the middle.</summary>
	static void Spot( Painter hud, Vector2 at, float unit )
	{
		hud.Stroke = new Stroke( Color.White.WithAlpha( 0.9f ), 1 * unit );
		foreach ( var (from, to) in new[] { (new Vector2( -4, 0 ), new Vector2( 0, -4 )), (new Vector2( 0, -4 ), new Vector2( 4, 0 )), (new Vector2( 4, 0 ), new Vector2( 0, 4 )), (new Vector2( 0, 4 ), new Vector2( -4, 0 )) } ) hud.Line( at + from * unit, at + to * unit );
	}

	static void Cross( Painter hud, Vector2 middle, float unit )
	{
		hud.Stroke = new Stroke( Color.White.WithAlpha( 0.75f ), 1 * unit );
		foreach ( var way in new[] { new Vector2( 1, 0 ), new Vector2( -1, 0 ), new Vector2( 0, 1 ), new Vector2( 0, -1 ) } ) hud.Line( middle + way * 3 * unit, middle + way * 9 * unit );
	}

	static void Picture( Painter hud, string name, Rect rect, Color tint )
	{
		if ( HudPicture.Load( name ) is { IsValid: true } texture ) hud.Texture( texture, rect, tint );
	}
}
