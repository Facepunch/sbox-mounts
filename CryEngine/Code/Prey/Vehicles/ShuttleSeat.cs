using System;
using System.Linq;
using Sandbox;

namespace Prey.Vehicles;

/// <summary>
/// A chair in the shuttle. Whoever sits in the pilot's flies it from their own machine: the mouse says where the nose is to go, which comes
/// after it as fast as something this heavy can.
/// </summary>
[Title( "Shuttle Seat" ), Category( "Prey" ), Icon( "airline_seat_recline_normal" )]
public sealed class ShuttleSeat : BaseChair, ICameraModifier
{
	/// <summary>How far off of the nose the pilot can aim, in degrees.</summary>
	const float Widest = 42;

	/// <summary>From behind: how far back the camera is and how far up, in metres.</summary>
	const float Back = 42, Up = 6;

	/// <summary>The lowest is the pilot's, and the others are taken in this order.</summary>
	[Property] public int Number { get; set; }

	/// <summary>This is the pilot's.</summary>
	public bool Flies => Number == 0;

	/// <summary>Where somebody stands who gets up while there's nothing beside the shuttle to stand on, in the shuttle.</summary>
	[Property] public Vector3 Aisle { get; set; }

	Shuttle shuttle;
	Shuttle Its => shuttle.IsValid() ? shuttle : shuttle = GetComponentInParent<Shuttle>();

	PlayerController seated;
	bool wasThirdPerson;
	ShuttleNote note;

	// What the pilot aims at, how far they look past that with the key held, and what's in the way of the camera behind it
	Rotation aim;
	Angles aside;
	float clear = Back * Space.Metre;
	TimeSince told = 1;

	/// <summary>Seats a player without them asking. Host only.</summary>
	internal void Take( PlayerController player )
	{
		if ( !CanEnter( player ) )
			return;
		player.GameObject.SetParent( SeatPosition ?? GameObject );
		using ( Rpc.FilterInclude( player.Network.Owner ?? Connection.Host ) )
			Sit( player );
	}

	/// <summary>Nobody gets from one chair straight into another: pressing the key again is for getting up.</summary>
	public override bool CanEnter( PlayerController player ) => base.CanEnter( player ) && Its is { Ready: true } && player.GetComponentInParent<BaseChair>() is null;

	/// <summary>Has them get off beside it while it's on the ground, and otherwise just stand up. The host asks right before.</summary>
	public override bool CanLeave( PlayerController player )
	{
		if ( ExitPoints is { Length: > 0 } && ExitPoints[0].IsValid() && Its.IsValid() )
			ExitPoints[0].WorldPosition = Its.Beside() ?? Its.WorldTransform.PointToWorld( Aisle );
		return base.CanLeave( player );
	}

	protected override void OnUpdate()
	{
		var now = GetOccupant();
		if ( now != seated )
		{
			if ( seated.IsValid() )
				LetGo( seated );
			seated = now;
			if ( now is not null && !now.IsProxy )
				Begin( now );
		}
		if ( Flies && seated.IsValid() && !seated.IsProxy && Its is { Ready: true } )
			Steer( seated );
	}

	void Begin( PlayerController player )
	{
		wasThirdPerson = player.ThirdPerson;
		// Everybody first sees where they are
		player.ThirdPerson = false;
		// However it lies there, it comes up level
		(aim, aside) = (Its.Weightless ? Its.WorldRotation : Rotation.FromYaw( Its.WorldRotation.Yaw() ), default);
		FirstLook.Make( player, default );
		if ( Flies )
			note = ShuttleNote.Open( Scene, Its );
	}

	void LetGo( PlayerController player )
	{
		note?.Close();
		note = null;
		if ( player.IsProxy )
			return;
		player.ThirdPerson = wasThirdPerson;
		if ( !Its.IsValid() || !player.Body.IsValid() )
			return;
		// By the time that they hear of it the shuttle is somewhere else, so it's their place in it that counts
		if ( Its.Speed > 2 || Its.Height > 2.2f || Its.Weightless )
		{
			player.WorldPosition = Its.WorldTransform.PointToWorld( Aisle );
			player.Transform.ClearInterpolation();
			player.Body.Velocity = Its.GetComponent<Rigidbody>()?.Velocity ?? default;
		}
	}

	void Steer( PlayerController player )
	{
		var its = Its.WorldRotation;
		float delta = Time.Delta;
		var look = Input.AnalogLook;
		float left = (Input.Down( "Left" ) ? 1 : 0) - (Input.Down( "Right" ) ? 1 : 0);

		if ( Input.Down( "Walk" ) )
			aside = new Angles( Math.Clamp( aside.pitch + look.pitch, -60, 60 ), Math.Clamp( aside.yaw + look.yaw, -150, 150 ), 0 );
		else
		{
			aside *= MathF.Exp( -delta * 6 );
			if ( Its.Weightless )
				aim *= Rotation.From( look.pitch, look.yaw, 0 );
			else
			{
				var to = aim.Angles();
				aim = Rotation.From( Math.Clamp( to.pitch + look.pitch, -60, 60 ), to.yaw + look.yaw, 0 );
			}
		}
		// Leaning takes it round, and where there's no up it rolls over
		if ( Its.Weightless )
			aim *= Rotation.FromRoll( -left * 45 * delta );
		else if ( !Its.Landed )
			aim = Rotation.FromYaw( left * 24 * delta ) * aim;

		// Never so far off that it would come round the other way
		float off = its.Distance( aim );
		if ( off > Widest )
			aim = Rotation.Slerp( its, aim, Widest / off );

		player.EyeAngles = (its.Inverse * Looks( its )).Angles();

		if ( told < 1 / 40f )
			return;
		told = 0;
		var move = new Vector3( (Input.Down( "Forward" ) ? 1 : 0) - (Input.Down( "Backward" ) ? 1 : 0), left, (Input.Down( "Jump" ) ? 1 : 0) - (Input.Down( "Duck" ) ? 1 : 0) );
		Its.Steer( move, Input.Down( "Run" ), aim );
	}

	/// <summary>Which way the pilot looks: at what they aim at, held the way that the shuttle is.</summary>
	Rotation Looks( Rotation its ) => Rotation.LookAt( aim.Forward, its.Up ) * aside.ToRotation();

	int ICameraModifier.CameraOrder => 100;

	/// <summary>From the pilot's eyes, or from behind all of it.</summary>
	void ICameraModifier.ModifyCamera( CameraComponent camera, ref CameraView view )
	{
		if ( Scene.Camera != camera || !seated.IsValid() || seated.IsProxy || Its is not { Ready: true } its )
			return;
		if ( !seated.ThirdPerson )
		{
			clear = Back * Space.Metre;
			if ( !Flies )
				return;
			view.Position = GetEyeTransform().Position;
			view.Rotation = Looks( its.WorldRotation );
			return;
		}

		// Passengers look around it as they please
		var way = Flies ? Rotation.LookAt( aim.Forward, its.Weightless ? its.WorldRotation.Up : Vector3.Up ) * aside.ToRotation() : its.WorldRotation * seated.EyeAngles.ToRotation();
		var middle = its.WorldTransform.PointToWorld( ShuttleSource.At( 0, 0, 3.5f ).Position );
		var to = middle + way.Backward * Back * Space.Metre + way.Up * Up * Space.Metre;
		var hit = Scene.Trace.Sphere( 12, middle, to ).WithoutTags( "trigger", "player", "npc" ).IgnoreGameObjectHierarchy( its.GameObject ).Run();
		float room = hit.Hit && !hit.StartedSolid ? MathF.Max( hit.Distance, 6 * Space.Metre ) : middle.Distance( to );
		clear = room < clear ? room : MathX.Lerp( clear, room, 1 - MathF.Exp( -Time.Delta * 3 ) );
		view.Position = middle + (to - middle).Normal * clear;
		view.Rotation = way;
	}

	protected override void OnDestroy()
	{
		var player = seated;
		note?.Close();
		note = null;
		if ( player.IsValid() && !player.IsProxy )
			player.ThirdPerson = wasThirdPerson;
		base.OnDestroy();
		// It may have been removed while it was high up. Nobody is hurt by that
		if ( player.IsValid() && !player.IsProxy && !Scene.IsLoading && Scene.PhysicsWorld.IsValid() )
		{
			var at = player.WorldPosition;
			var ground = Scene.Trace.Ray( at + Vector3.Up * 10, at - Vector3.Up * 16000 ).WithoutTags( "trigger", "player", "npc" ).IgnoreDynamic().Run();
			if ( ground.Hit && !ground.StartedSolid )
				player.WorldPosition = ground.HitPosition + Vector3.Up;
		}
	}
}
