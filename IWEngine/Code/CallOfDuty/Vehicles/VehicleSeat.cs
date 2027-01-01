namespace IWEngine.CallOfDuty;

/// <summary>A place in a vehicle. Sandbox knows chairs, so it puts weapons away and tells who sits where.</summary>
[Title( "Call of Duty Seat" ), Category( "Call of Duty" ), Icon( "airline_seat_recline_normal" )]
public sealed class VehicleSeat : BaseChair
{
	/// <summary>How high a chair is that Sandbox's avatars sit on.</summary>
	internal const float AvatarSeat = 18;
	/// <summary>How far behind a gun they stand, as they don't lean away from it like the soldiers do.</summary>
	internal const float AvatarBack = 11;
	const float ExitRadius = 15, ExitHeight = 68, ExitLift = 20;

	/// <summary>Which one of the vehicle's.</summary>
	[Property] public int Number { get; set; }

	Vehicle _vehicle;
	internal Vehicle Vehicle => _vehicle.IsValid() ? _vehicle : _vehicle = GetComponentInParent<Vehicle>();
	internal SeatKind Kind => Vehicle?.Kind?.Seats.ElementAtOrDefault( Number ).Kind ?? SeatKind.Driver;
	/// <summary>Whoever sits here, a player or one of the soldiers.</summary>
	internal GameObject Person => IsOccupied ? GetOccupant()?.GameObject ?? GetOccupant<EnemySoldier>()?.GameObject : null;

	/// <summary>The last one who looked around from here.</summary>
	PlayerController _looking;

	public override bool CanEnter( PlayerController player ) => base.CanEnter( player ) && Vehicle is { IsWreck: false } vehicle && vehicle.IsOpenTo( player.GameObject );

	/// <summary>Called right before someone gets out, which is when it matters where there is room.</summary>
	public override bool CanLeave( PlayerController player )
	{
		FindExits();
		return base.CanLeave( player );
	}

	/// <summary>Leave only those ways out that aren't in a wall.</summary>
	internal void FindExits()
	{
		if ( Vehicle is not { Exits: { Length: > 0 } all } vehicle ) return;
		var free = all.Where( x => x.IsValid() && IsFree( vehicle, x.WorldPosition ) ).ToArray();
		ExitPoints = free.Length > 0 ? free : [all[^1]];
	}

	bool IsFree( Vehicle vehicle, Vector3 at )
	{
		var box = new BBox( new Vector3( -ExitRadius, -ExitRadius, ExitLift ), new Vector3( ExitRadius, ExitRadius, ExitHeight ) );
		var middle = vehicle.Kind is { IsMounted: true } ? WorldPosition + Vector3.Up * 40 : vehicle.WorldPosition + Vector3.Up * 60;
		return !Scene.Trace.Box( box, at, at ).IgnoreGameObjectHierarchy( vehicle.GameObject ).WithoutTags( "trigger" ).Run().Hit
			&& !Scene.Trace.Ray( middle, at + Vector3.Up * 40 ).IgnoreGameObjectHierarchy( vehicle.GameObject ).WithoutTags( "trigger", "player", "npc" ).Run().Hit;
	}

	/// <summary>Where someone looks stays the same when the vehicle turns under them.</summary>
	public override Transform CalculateEyeTransform( PlayerController controller )
	{
		if ( _looking != controller )
		{
			_looking = controller;
			if ( !controller.IsProxy ) controller.EyeAngles = new( 0, Vehicle?.FacingOf( this ) ?? WorldRotation.Yaw(), 0 );
		}
		var eyes = controller.EyeAngles;
		if ( Vehicle is { Kind.IsMounted: true } post ) eyes = post.Limit( eyes );
		else eyes.pitch = Math.Clamp( eyes.pitch, -70, 60 );
		if ( !controller.IsProxy && eyes != controller.EyeAngles ) controller.EyeAngles = eyes;
		return new( Vehicle?.EyesOf( this ) ?? WorldPosition + Vector3.Up * 40, eyes.ToRotation() );
	}

	// Chairs stop people from looking behind them, by where that is in the world
	protected override void OnEnabled()
	{
		base.OnEnabled();
		(YawRange, PitchRange) = (new( -100000, 100000 ), new( -70, 60 ));
	}

	protected override void OnFixedUpdate()
	{
		if ( !IsOccupied ) _looking = null;
	}
}
