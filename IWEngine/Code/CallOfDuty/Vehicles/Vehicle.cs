namespace IWEngine.CallOfDuty;

/// <summary>
/// A tank, car or big gun of United Offensive that people can use. The host moves it and shoots, whoever sits in it only says what
/// they want, and everyone shows it.
/// </summary>
[Title( "Call of Duty Vehicle" ), Category( "Call of Duty" ), Icon( "directions_car" )]
public sealed partial class Vehicle : Component, Component.IPressable, Component.IDamageable, ICameraModifier
{
	internal const string Tag = "cod_vehicle";
	const float FullHealth = 900, WreckTime = 30, SmokeShare = 0.35f, Certain = 100000;
	const float BlastRadius = 300, TankBlast = 150, CarBlast = 80, LeastBlast = 10;

	/// <summary>Which one, see <see cref="VehicleKind.Id"/>.</summary>
	[Property, Sync( SyncFlags.FromHost )] public string KindName { get; set; }
	/// <summary>What it looks like, by the game's name for that.</summary>
	[Property, Sync( SyncFlags.FromHost )] public string ModelName { get; set; }
	[Property] public Rigidbody Body { get; set; }
	[Property] public SkinnedModelRenderer Renderer { get; set; }
	[Property] public VehicleSeat[] Seats { get; set; } = [];
	/// <summary>Where people get out. The last one is on top, for when there is no room around it.</summary>
	[Property] public GameObject[] Exits { get; set; } = [];
	[Property] public VehicleGun MainGun { get; set; }
	[Property] public VehicleGun SideGun { get; set; }
	[Property] public VehicleGun TopGun { get; set; }

	[Sync( SyncFlags.FromHost )] public float Health { get; set; } = FullHealth;
	public float MaxHealth => FullHealth;
	/// <summary>It blew up, and this is what's left.</summary>
	[Sync( SyncFlags.FromHost )] public bool IsWreck { get; private set; }
	/// <summary>Whose it is in a match, which can change. Nobody's means that anyone can use it.</summary>
	internal Team Owner { get => (Team)SentOwner; set => SentOwner = (int)value; }
	[Sync( SyncFlags.FromHost )] int SentOwner { get; set; }
	/// <summary>How far an enemy is with making it theirs.</summary>
	[Sync( SyncFlags.FromHost )] internal float TakenOver { get; private set; }
	/// <summary>How long what's left stays there.</summary>
	internal float StaysFor { get; set; } = WreckTime;
	/// <summary>It belongs to the map, so nothing pushes it around.</summary>
	internal bool IsAnchored { get; set; }

	static GameMount Mount => Sandbox.Mounting.Directory.Get( GameMount.Id ) as GameMount;
	VehicleKind _kind;
	object _kindOf;
	internal VehicleKind Kind
	{
		get
		{
			if ( Mount is not { } mount ) return null;
			if ( _kindOf == mount.Vehicles && _kind?.Id == KindName ) return _kind;
			_kindOf = mount.Vehicles;
			return _kind = mount.GetVehicle( KindName );
		}
	}
	VehicleRig Rig => Mount is { } mount ? Kind?.RigOf( mount, ModelName ) : null;

	/// <summary>The one who drives it, or nobody.</summary>
	internal GameObject Driver => PersonIn( SeatKind.Driver );
	internal GameObject PersonIn( SeatKind kind ) => Seats.FirstOrDefault( x => x.IsValid() && x.Kind == kind )?.Person;
	internal IEnumerable<GameObject> People => Seats.Where( x => x.IsValid() ).Select( x => x.Person ).Where( x => x.IsValid() );
	internal static VehicleSeat SeatOf( GameObject person ) => person.IsValid() ? person.GetComponentInParent<VehicleSeat>() : null;
	internal static VehicleSeat SeatOf( Component person ) => person.IsValid() ? SeatOf( person.GameObject ) : null;
	/// <summary>When someone last was in it.</summary>
	internal TimeSince SinceUsed { get; private set; } = 0;

	/// <summary>Whether someone could get in, as far as the sides of a match go.</summary>
	internal bool IsOpenTo( GameObject person )
	{
		if ( !Match.IsRunning ) return true;
		// Not next to an enemy
		return !Match.IsFrozen && People.All( x => Match.Current.AreEnemies( Match.FighterOf( person ), x ) != true ) && Match.Current.CanDrive( person, this );
	}

	// Getting in

	bool IPressable.CanPress( IPressable.Event e ) => PlayerOf( e ) is { } player && IsOfferedTo( player );

	/// <summary>Whether a player could get in right now, from where they are.</summary>
	internal bool IsOfferedTo( PlayerController player ) => !IsWreck && VehicleSystem.SinceOut > 0.4f && !SeatOf( player ).IsValid() && FreeSeat( player.WorldPosition ).IsValid() && IsBehind( player.WorldPosition ) && IsOpenTo( player.GameObject );

	bool IPressable.Press( IPressable.Event e )
	{
		if ( PlayerOf( e ) is not { } player ) return false;
		Enter( player, -1 );
		return true;
	}

	IPressable.Tooltip? IPressable.GetTooltip( IPressable.Event e ) => IsWreck || Kind is not { } kind || Match.IsRunning && Match.ClassicHud ? null : new IPressable.Tooltip( kind.Title, kind.IsFixed ? "gps_fixed" : "directions_car", "" );

	static PlayerController PlayerOf( IPressable.Event e ) => e.Source is PlayerController player ? player : e.Source.IsValid() ? e.Source.GetComponentInParent<PlayerController>() : null;

	/// <summary>The driver's place when that is free, or else the closest one.</summary>
	VehicleSeat FreeSeat( Vector3 from ) => Seats.Where( x => x.IsValid() && !x.IsOccupied ).OrderBy( x => x.Kind == SeatKind.Driver ? 0 : 1 + x.WorldPosition.Distance( from ) ).FirstOrDefault();

	/// <param name="number">Which seat, or below zero for any.</param>
	[Rpc.Host]
	internal void Enter( PlayerController player, int number )
	{
		if ( IsWreck || !player.IsValid() || Rpc.Caller != player.Network.Owner && Rpc.Caller?.IsHost != true || !IsOpenTo( player.GameObject ) ) return;
		var old = SeatOf( player );
		if ( old.IsValid() && old.Vehicle != this || !old.IsValid() && player.WorldPosition.Distance( WorldPosition ) > 400 ) return;
		var seat = number < 0 ? FreeSeat( player.WorldPosition ) : Seats.ElementAtOrDefault( number );
		if ( !seat.IsValid() || seat.IsOccupied || !IsBehind( player.WorldPosition ) ) return;
		if ( old.IsValid() ) old.Eject( player );
		seat.Sit( player );
		if ( !old.IsValid() && seat.Kind == SeatKind.Driver ) ShowStart();
	}

	// Getting hurt

	/// <summary>Those who were in it when it blew up, and who did that.</summary>
	readonly List<(GameObject Person, GameObject Attacker, GameObject Weapon)> _doomed = [];
	TimeUntil _gone;
	TimeSince _sinceImpact = 10;

	void IDamageable.OnDamage( in DamageInfo damage )
	{
		if ( IsProxy ) return;
		if ( IsWreck || Kind is not { } kind || kind.IsFixed || damage.Damage <= 0 ) return;
		if ( Match.IsFrozen || Match.IsRunning && !Match.Current.CanHurt( damage.Attacker, this ) ) return;
		bool blast = damage.Tags.Contains( "explosion" );
		if ( !blast && !kind.File.FeelsBullets && damage.Damage < Certain ) return;
		float amount = damage.Damage * kind.File.ShareAt( blast ? SideOf( damage.Origin ) : "Bullet" );
		Health = MathF.Max( 0, Health - amount );
		Match.MarkVehicle( damage, Health <= 0 );
		if ( Health <= 0 ) BlowUp( damage.Attacker, damage.Weapon );
	}

	/// <summary>Which side of it something came from, by the game's name for that.</summary>
	string SideOf( Vector3 from )
	{
		var way = WorldTransform.PointToLocal( from );
		if ( way.z < 10 && MathF.Abs( way.x ) < Kind.File.Front && MathF.Abs( way.y ) < 60 ) return "Under";
		return MathF.Abs( way.y ) > MathF.Abs( way.x ) ? "Side" : way.x > 0 ? "Front" : "Behind";
	}

	/// <summary>Take everything that's in it along.</summary>
	internal void BlowUp( GameObject attacker, GameObject weapon )
	{
		if ( IsWreck || !Networking.IsHost ) return;
		(IsWreck, Health, _gone) = (true, 0, StaysFor);
		foreach ( var seat in Seats.Where( x => x.IsValid() && x.IsOccupied ) )
		{
			var person = seat.Person;
			if ( !person.IsValid() ) continue;
			seat.FindExits();
			if ( person.GetComponent<PlayerController>() is { } player ) seat.Eject( player );
			else person.GetComponent<EnemySoldier>()?.ExitSeat( null );
			_doomed.Add( (person, attacker, weapon) );
		}
		ShowBlast();
		Blasts.Hurt( BlastRadius, Kind?.IsTank == true ? TankBlast : CarBlast, LeastBlast, WorldPosition + Vector3.Up * 50, GameObject, attacker, weapon, float.MaxValue, true );
	}

	/// <summary>They have to be out before they can die.</summary>
	void EndDoomed()
	{
		foreach ( var (person, attacker, weapon) in _doomed.ToArray() )
		{
			if ( person.IsValid() && SeatOf( person ).IsValid() ) continue;
			_doomed.Remove( (person, attacker, weapon) );
			if ( !person.IsValid() ) continue;
			var damage = new DamageInfo { Damage = 10000, Attacker = attacker.IsValid() ? attacker : person, Weapon = weapon, Origin = WorldPosition, Position = person.WorldPosition + Vector3.Up * 40, Impulse = Vector3.Up * 12000 };
			damage.Tags.Add( "explosion" );
			person.GetComponent<IDamageable>()?.OnDamage( damage );
		}
	}

	protected override void OnStart()
	{
		if ( Networking.IsHost && Kind is { } kind && Owner == Team.None && Match.IsRunning ) Owner = kind.Team;
	}

	protected override void OnFixedUpdate()
	{
		if ( IsProxy || Kind is not { } kind || !Body.IsValid() ) return;
		if ( _doomed.Count > 0 ) EndDoomed();
		if ( IsWreck )
		{
			if ( _gone && _doomed.Count == 0 ) GameObject.Destroy();
			return;
		}
		PushNpcs();
		if ( WorldPosition.z < -30000 )
		{
			if ( kind.IsMounted ) GameObject.Destroy();
			else BlowUp( null, null );
		}
		foreach ( var seat in Seats )
			if ( seat.IsValid() && seat.IsOccupied ) SinceUsed = 0;
			else if ( seat.IsValid() ) _orders[seat.Number] = default;
		float taken = TakenOver;
		if ( Driver.IsValid() && Match.IsRunning && !Match.Current.TakesOver( this, Driver, ref taken ) ) _orders[0] = default;
		else if ( !Driver.IsValid() ) taken = 0;
		if ( taken != TakenOver ) TakenOver = taken;
		if ( kind.IsFixed ) Rest();
		else Drive( kind );
		Shoot( kind );
	}

	/// <summary>Big guns stay where they are once they stand.</summary>
	void Rest()
	{
		if ( IsAnchored && Body.MotionEnabled && Body.Velocity.Length < 2 && _sinceSpawn > 1 ) Body.MotionEnabled = false;
	}
	TimeSince _sinceSpawn = 0;
}

/// <summary>One of a vehicle's guns, so that others can tell what killed them.</summary>
[Hide]
public sealed class VehicleGun : Component
{
	/// <summary>The game's name for it.</summary>
	[Property] public string GunName { get; set; }

	internal Formats.WeaponFile Weapon => (Sandbox.Mounting.Directory.Get( GameMount.Id ) as GameMount)?.GetVehicleGun( GunName );
}
