namespace IWEngine.CallOfDuty;

// The machine guns that stand around in maps
public sealed partial class Vehicle
{
	/// <summary>How far behind it people stand, and how far they can be from it to take it.</summary>
	const float PostBack = 46, PostReach = 110;
	const float FloorAbove = 6, FloorBelow = 90, FloorEvery = 0.1f, FloorRest = 3;

	/// <summary>How far it turns to the left, right, up and down, where a map says so. Nothing means as far as its kind does.</summary>
	[Property, Sync( SyncFlags.FromHost )] public Vector4 Arcs { get; set; }

	(float Left, float Right, float Up, float Down) Reach
	{
		get
		{
			static float or( float own, float usual ) => own > 0 ? own : usual;
			var file = Kind.File;
			return (or( Arcs.x, file.Number( "turretGunnerHorizSpanLeft", 180 ) ), or( Arcs.y, file.Number( "turretGunnerHorizSpanRight", 180 ) ), or( Arcs.z, file.TopUp ), or( Arcs.w, file.TopDown ));
		}
	}

	/// <summary>Nobody takes it from in front of its barrel.</summary>
	bool IsBehind( Vector3 at ) => Kind is not { IsMounted: true } || WorldTransform.PointToLocal( at ) is var from && from.x < 0 && from.WithZ( 0 ).Length < PostReach;

	/// <summary>Whether it can be turned to something.</summary>
	internal bool CanPointAt( Vector3 at )
	{
		var way = Rotation.LookAt( WorldTransform.PointToLocal( at ) - Vector3.Up * 13 ).Angles();
		var (left, right, up, down) = Reach;
		return way.yaw < left && way.yaw > -right && way.pitch > -up && way.pitch < down;
	}

	/// <summary>Where a gunner may look.</summary>
	internal Angles Limit( Angles eyes )
	{
		var (left, right, up, down) = Reach;
		float yaw = WorldRotation.Yaw();
		return new( Math.Clamp( eyes.pitch, -up, down ), yaw + Math.Clamp( MathX.DeltaDegrees( yaw, eyes.yaw ), -right, left ), 0 );
	}

	/// <summary>Where someone has to go to use it.</summary>
	internal Vector3 PostAt => Seats.FirstOrDefault() is { IsValid: true } seat ? seat.WorldPosition : WorldPosition;
	/// <summary>Where the barrel points.</summary>
	internal Angles BarrelAngles => new Angles( TopPitch, WorldRotation.Yaw() + TopYaw, 0 );

	/// <summary>The height of what a gunner stands on, from the gun.</summary>
	float? _floor;
	TimeUntil _nextFloor = 0;

	/// <summary>Whoever uses it goes around it with the barrel, with both feet on the ground.</summary>
	void PlaceGunner( VehicleRig rig, VehicleSeat seat )
	{
		int gun = rig.NumberOf( "tag_secondary_gun" );
		if ( gun < 0 ) return;
		float yaw = _pose[rig.NumberOf( "tag_secondary_flash" )].Rotation.Yaw();
		var place = _pose[gun].Position + Rotation.FromYaw( yaw ).Backward * PostBack;
		if ( _nextFloor )
		{
			_nextFloor = seat.IsOccupied ? FloorEvery : FloorRest;
			var from = WorldTransform.PointToWorld( place );
			var hit = Scene.Trace.Ray( from + Vector3.Up * FloorAbove, from + Vector3.Down * FloorBelow ).IgnoreGameObjectHierarchy( GameObject ).WithoutTags( "trigger", "player", "npc", "playercontroller", "projectile", "ragdoll", Tag ).Run();
			if ( hit.Hit && !hit.StartedSolid ) _floor = hit.HitPosition.z - WorldPosition.z;
		}
		seat.WorldTransform = new Transform( WorldTransform.PointToWorld( place ).WithZ( WorldPosition.z + (_floor ?? (Kind.Post == Stance.Prone ? 0 : -44)) ), Rotation.FromYaw( WorldRotation.Yaw() + yaw ) );
		// They get off right where they are, or next to that
		var ways = new[] { Vector3.Zero, Vector3.Backward * 30, Vector3.Left * 34, Vector3.Right * 34, Vector3.Up * 4 };
		for ( int i = 0; i < Exits.Length && i < ways.Length; i++ )
			if ( Exits[i].IsValid() ) Exits[i].WorldTransform = new Transform( seat.WorldTransform.PointToWorld( ways[i] ) + Vector3.Up, seat.WorldRotation );
	}

	/// <summary>The one who uses it on this computer has it right where they look.</summary>
	void Follow()
	{
		if ( Kind is not { IsMounted: true } || VehicleSystem.Mine is not { } seat || seat.Vehicle != this || seat.GetOccupant() is not { } player ) return;
		var eyes = Limit( player.EyeAngles );
		(_seen.TopYaw, _seen.TopPitch) = (MathX.DeltaDegrees( WorldRotation.Yaw(), eyes.yaw ), eyes.pitch);
	}

	/// <summary>What a gunner sees, which shakes with every shot.</summary>
	void LookOver( PlayerController player, ref CameraView view )
	{
		var gun = Kind.TopGun;
		view.FieldOfView = Gun.ZoomTo( view.FieldOfView, gun.Number( "turret_fov", 55 ) );
		if ( _sinceTopShown < 0.1f ) view.Rotation *= new Angles( Game.Random.Float( -1, 1 ) * gun.Number( "vertViewJitter", 0.15f ), Game.Random.Float( -1, 1 ) * gun.Number( "horizViewJitter", 0.15f ), 0 ).ToRotation();
	}
}
