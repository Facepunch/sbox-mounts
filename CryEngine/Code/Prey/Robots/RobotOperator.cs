using System;
using System.Collections.Generic;
using System.Linq;
using Sandbox;
using Sandbox.Npcs;
using Sandbox.Npcs.Layers;
using Sandbox.Npcs.Schedules;

namespace Prey;

/// <summary>
/// One of the operators, which float about. Those on people's side look after them when asked to, and turn their tools on
/// what's hostile. Military ones have a laser. One that a Technopath got to goes for people, for good.
/// </summary>
[Title( "Operator" ), Category( "Prey" ), Icon( "smart_toy" )]
public sealed class RobotOperator : Robot
{
	/// <summary>How far it wanders from where it is, in units.</summary>
	[Property] public float WanderRadius { get; set; } = 400;

	/// <summary>Seconds that it lies in the air, dead, before it goes off.</summary>
	const float DeathLasts = 2;

	/// <summary>Seconds from one time that a ray or flame harms to the next.</summary>
	const float Tick = 0.2f;

	internal override float StunLasts => 5;

	int hitsDone;
	Vector3 aim;
	bool helped;
	TimeUntil nextTick, dodgeAgain, steady;
	float recentDamage;
	TimeSince lastHit, lastFight = 100;

	internal FlyingLayer Flying => Movement as FlyingLayer;

	// ---- What to do next

	protected override BaseSchedule SelectSchedule()
	{
		if ( !Ready || dying )
			return GetSchedule<RobotRestSchedule>();
		if ( Action is not null )
			return GetSchedule<RobotMoveSchedule>();

		if ( FindTarget() is { } target )
		{
			var fight = GetSchedule<RobotFightSchedule>();
			fight.Target = target;
			return fight;
		}
		if ( searches && lastFight < 12 )
		{
			// Where it last saw them, and then it has done what it could
			searches = false;
			var search = GetSchedule<RobotSearchSchedule>();
			search.Spot = lastSeenAt;
			return search;
		}

		var company = PlayerNear( 3.2f );
		if ( company is not null && greetAgain )
		{
			greetAgain = Game.Random.Float( 25, 50 );
			var greet = GetSchedule<RobotGreetSchedule>();
			greet.Player = company;
			return greet;
		}
		Say( Bark.Wander );
		if ( Game.Random.Float() < 0.4f && Kind.AllMoves.Where( x => x.Name is "look" or "lookup" or "hack" or "drop" ).ToArray() is { Length: > 0 } shows )
		{
			// It doesn't drop something at every turn
			Do( Game.Random.FromArray( Game.Random.Float() < 0.8f ? shows.Where( x => x.Name.StartsWith( "look" ) ).ToArray() : shows ) );
			return GetSchedule<RobotMoveSchedule>();
		}
		var wander = GetSchedule<WanderSchedule>();
		wander.Radius = WanderRadius;
		return wander;
	}

	bool searches;
	TimeUntil greetAgain;

	GameObject PlayerNear( float within )
		=> IsCorrupted || Faction == Factions.Enemy ? null : Scene.GetAllComponents<PlayerController>().Select( x => x.GameObject )
			.Where( x => IsLiveTarget( x ) && DistanceTo( x ) < within && Sees( x ) ).OrderBy( DistanceTo ).FirstOrDefault();

	readonly HashSet<GameObject> noticed = new();

	/// <summary>Whether this is the first it has seen of someone.</summary>
	internal bool Notices( GameObject target ) => noticed.Add( target );

	TimeUntil nextFeel;
	float level;

	/// <summary>Keeps it at its height while it isn't going anywhere, which the engine only sees to on the way.</summary>
	void Float( float delta )
	{
		if ( Flying is not { } flying || flying.Status == MovementLayer.MovementStatus.Moving || PhysicsCarrier.IsValid() || current is { Kind: MoveKind.Ram } )
			return;
		if ( nextFeel )
		{
			nextFeel = 0.2f;
			// One that's out sinks, and only its last strength holds it up
			level = Below( WorldPosition ).z + Kind.Hover * (Stunned ? 0.45f : 1) * Space.Metre;
		}
		float step = Math.Clamp( (level - WorldPosition.z) * 3, -90, 70 ) * delta;
		if ( MathF.Abs( step ) < 0.01f )
			return;
		var trace = Sweep( Vector3.Up * step );
		if ( !trace.StartedSolid )
			WorldPosition += Vector3.Up * step * trace.Fraction;
	}

	private protected override void Decide( float delta )
	{
		Float( delta );
		if ( ActiveSchedule is RobotFightSchedule || current is not null && Target.IsValid() && current.Kind is not (MoveKind.Scan or MoveKind.Show) )
		{
			lastFight = 0;
			searches = true;
		}
		Mood = lastFight < 1.5f ? TyphonMood.Combat : lastFight < 12 && ActiveSchedule is RobotSearchSchedule ? TyphonMood.Search : TyphonMood.Idle;
	}

	/// <summary>A move that would do from here, or null. The more it's worth, the likelier.</summary>
	internal Move PickMove( GameObject target )
	{
		if ( !Ready || Action is not null || !target.IsValid() )
			return null;
		float distance = DistanceTo( target );
		var able = Kind.Moves.Where( x => distance >= x.Near && distance <= x.Far && Rested( x ) ).ToArray();
		if ( able.Length == 0 || !Sees( target ) )
			return null;
		float pick = Game.Random.Float() * able.Sum( x => x.Weight );
		foreach ( var move in able )
		{
			pick -= move.Weight;
			if ( pick <= 0 )
				return move;
		}
		return able[^1];
	}

	/// <summary>The ground under a place. It goes to a height above that, not above where it already is.</summary>
	internal Vector3 Below( Vector3 at )
	{
		var ground = Scene.Trace.Ray( at + Vector3.Up * 20, at - Vector3.Up * 3000 ).IgnoreGameObjectHierarchy( GameObject ).WithoutTags( "trigger", "player", "npc" ).IgnoreDynamic().Run();
		// Over nothing at all it stays as high as it is, and doesn't climb forever
		return ground.Hit ? ground.HitPosition : at - Vector3.Up * Kind.Hover * Space.Metre;
	}

	internal void TurnTo( Vector3 at, float delta, float quickly = 1 )
	{
		var to = (at - WorldPosition).WithZ( 0 );
		if ( to.Length > 1 )
			WorldRotation = Rotation.Slerp( WorldRotation, Rotation.LookAt( to.Normal ), Math.Clamp( delta * Kind.Turn * quickly, 0, 1 ) );
	}

	// ---- Doing it

	private protected override void Begin( Move move )
	{
		Movement?.Stop();
		hitsDone = 0;
		helped = false;
		nextTick = 0;
		var at = Target.IsValid() ? Typhon.MiddleOf( Target ) : Middle + WorldRotation.Forward * 200;
		aim = (at - Middle).Normal;
		switch ( move.Kind )
		{
			case MoveKind.Beam:
				// It begins to one side of them, and is drawn across
				float side = Game.Random.Float() < 0.5f ? -1 : 1;
				aim = Rotation.FromYaw( side * move.Sweep ) * aim;
				if ( move.Slips > 0 && Target.IsValid() )
					Flying?.MoveTo( Below( WorldPosition + WorldRotation.Left * side * move.Slips * Space.Metre ), 15, Flying.RunSpeed, Target );
				Say( Bark.Taunt );
				break;

			case MoveKind.Ram:
				Say( Bark.Charge, true );
				break;

			case MoveKind.Zap or MoveKind.Flame:
				Say( Bark.Taunt );
				break;
		}
	}

	private protected override void Act( float delta )
	{
		var move = current;
		float age = animator.Age;
		switch ( move.Kind )
		{
			case MoveKind.Show:
				Carry( animator.MotionBetween( previousAge, age ).Position );
				if ( dying )
				{
					if ( age >= DeathLasts || animator.Finished )
						Perish();
					return;
				}
				if ( move.Name == "stunned" && !Stunned || move.Name == "dazed" && dazed )
				{
					Do( null );
					return;
				}
				break;

			case MoveKind.Strike or MoveKind.Zap:
				if ( Target.IsValid() )
					TurnTo( Target.WorldPosition, delta );
				while ( hitsDone < move.Hits.Length && age >= animator.LastBegins + move.Hits[hitsDone] )
				{
					hitsDone++;
					if ( move.Kind == MoveKind.Zap )
						Zap( move );
					else
						Strike( move );
					if ( !IsValid || gone || current != move )
						return;
				}
				break;

			case MoveKind.Beam:
				ActBeam( move, age, delta );
				break;

			case MoveKind.Flame:
				ActFlame( move, age, delta );
				break;

			case MoveKind.Ram:
				ActRam( move, age, delta );
				break;

			case MoveKind.Scan:
				ActScan( move, age, delta );
				break;
		}
		if ( IsValid && !gone && current == move && animator.Finished )
			Do( null );
	}

	/// <summary>Is carried along by its animation, up to whatever is in the way.</summary>
	void Carry( Vector3 step )
	{
		step = WorldRotation * step;
		if ( step.Length < 0.01f )
			return;
		var trace = Sweep( step );
		WorldPosition += step * (trace.StartedSolid ? 0 : trace.Fraction);
	}

	SceneTraceResult Sweep( Vector3 step )
	{
		float radius = Kind.Radius * Space.Metre;
		return Scene.Trace.Sphere( radius, Middle, Middle + step ).IgnoreGameObjectHierarchy( GameObject ).WithoutTags( "trigger" ).Run();
	}

	/// <summary>What's in the way from one place toward another.</summary>
	SceneTraceResult Line( Vector3 from, Vector3 direction, float far )
		=> Scene.Trace.Ray( from, from + direction * far ).IgnoreGameObjectHierarchy( GameObject ).WithoutTags( "trigger" ).UseHitboxes().Run();

	void Strike( Move move )
	{
		var hand = BonePosition( move.Bone );
		foreach ( var victim in Around( (Middle + hand) / 2, (move.Radius + move.Far) * 0.5f * Space.Metre + 20, false ).ToArray() )
		{
			var to = Typhon.MiddleOf( victim ) - Middle;
			if ( to.WithZ( 0 ).Length > (move.Far + move.Radius) * Space.Metre || to.WithZ( 0 ).Normal.Dot( WorldRotation.Forward ) < 0.3f )
				continue;
			Hurt( victim, move.Damage, to.Normal, "shock" );
			Push( victim, (to.WithZ( 0 ).Normal + Vector3.Up * 0.4f) * move.Push * Space.Metre );
		}
	}

	/// <summary>Lightning jumps over to someone.</summary>
	void Zap( Move move )
	{
		var from = BonePosition( move.Bone );
		var at = Target.IsValid() ? Typhon.MiddleOf( Target ) : from + WorldRotation.Forward * move.Far * Space.Metre;
		var hit = Line( from, (at - from).Normal, move.Far * 1.25f * Space.Metre );
		Bolt( from, hit.EndPosition );
		if ( !hit.Hit || WholeOf( hit.GameObject ) is not { } victim || !Harms( victim ) )
			return;
		Hurt( victim, move.Damage, hit.Direction, "shock" );
		Push( victim, (hit.Direction.WithZ( 0 ) + Vector3.Up * 0.35f) * move.Push * Space.Metre );
	}

	[Rpc.Broadcast( NetFlags.HostOnly )]
	void Bolt( Vector3 from, Vector3 to ) => RobotEffects.Bolt( Scene, from, to );

	void ActBeam( Move move, float age, float delta )
	{
		if ( Target.IsValid() )
			TurnTo( Target.WorldPosition, delta );
		Firing = age >= move.From && age < move.Until && !Stunned;
		var from = BonePosition( move.Bone );
		if ( Target.IsValid() && (age >= move.From || move.Sweep <= 0) )
			aim = Toward( aim, (Typhon.MiddleOf( Target ) - from).Normal, move.ShotTurn * delta );
		// It can't fire through itself
		if ( aim.Dot( WorldRotation.Forward ) < 0.35f )
			aim = Toward( aim, WorldRotation.Forward, 200 * delta );
		var hit = Line( from, aim, 40 * Space.Metre );
		AimAt = hit.EndPosition;
		if ( age >= move.Until )
		{
			Do( null );
			return;
		}
		if ( !Firing || !nextTick )
			return;
		nextTick = Tick;
		if ( hit.Hit && WholeOf( hit.GameObject ) is { } victim && Harms( victim ) )
			Hurt( victim, move.Damage * Tick, aim );
	}

	static Vector3 Toward( Vector3 from, Vector3 to, float degrees )
	{
		float apart = MathX.RadianToDegree( MathF.Acos( Math.Clamp( from.Dot( to ), -1, 1 ) ) );
		return apart < 0.01f ? to : Vector3.Slerp( from, to, Math.Min( degrees / apart, 1 ) ).Normal;
	}

	void ActFlame( Move move, float age, float delta )
	{
		Firing = age >= move.From && age < move.Until && !Stunned;
		var from = BonePosition( move.Bone );
		if ( Target.IsValid() )
		{
			TurnTo( Target.WorldPosition, delta );
			aim = Toward( aim, (Typhon.MiddleOf( Target ) - from).Normal, 120 * delta );
			// It doesn't let them get away meanwhile
			if ( age < move.Until && nextTick && Flying is { } flying )
			{
				if ( DistanceTo( Target ) > Kind.Closest + 0.3f )
					flying.MoveTo( Below( Target.WorldPosition ), (Kind.Closest + 0.2f) * Space.Metre, flying.RunSpeed * 0.75f, Target );
				else if ( DistanceTo( Target ) < Kind.Closest * 0.75f )
					// Its arm would reach past them
					flying.MoveTo( Below( WorldPosition + (WorldPosition - Target.WorldPosition).WithZ( 0 ).Normal * Space.Metre ), 10, flying.RunSpeed * 0.75f, Target );
				else
					flying.Stop();
			}
		}
		AimAt = from + aim * move.Far * Space.Metre;
		if ( !nextTick )
			return;
		nextTick = Tick;
		if ( !Firing )
			return;
		foreach ( var victim in Around( from + aim * move.Far * 0.5f * Space.Metre, move.Far * 0.7f * Space.Metre, false ).ToArray() )
		{
			var to = Typhon.MiddleOf( victim ) - from;
			float apart = MathX.RadianToDegree( MathF.Acos( Math.Clamp( to.Normal.Dot( aim ), -1, 1 ) ) );
			// Up close there's no missing them
			bool beside = Typhon.MiddleOf( victim ).Distance( Middle ) < 1.7f * Space.Metre && (Typhon.MiddleOf( victim ) - Middle).Dot( WorldRotation.Forward ) > 0;
			if ( !beside && (to.Length > move.Far * Space.Metre || apart > move.Radius + 1200 / MathF.Max( to.Length, 20 )) )
				continue;
			var wall = Scene.Trace.Ray( from, from + to ).IgnoreGameObjectHierarchy( GameObject ).IgnoreGameObjectHierarchy( victim ).WithoutTags( "trigger", "npc", "player" ).IgnoreDynamic().Run();
			if ( !wall.Hit )
				Hurt( victim, move.Damage * Tick, aim, "burn" );
		}
	}

	/// <summary>Works itself up, flies at someone, and goes off at the first thing it hits.</summary>
	void ActRam( Move move, float age, float delta )
	{
		var to = Target.IsValid() ? Typhon.MiddleOf( Target ) - Middle : aim * 100;
		if ( age < move.From )
		{
			if ( Target.IsValid() )
				TurnTo( Target.WorldPosition, delta );
			aim = to.Normal;
			AimAt = Middle + to;
			return;
		}

		Firing = true;
		if ( to.Length > 1.5f * Space.Metre )
			aim = Toward( aim, to.Normal, move.ShotTurn * delta );
		AimAt = Middle + aim * 100;
		TurnTo( WorldPosition + aim * 100, delta, 2 );
		var step = aim * move.ShotSpeed * Space.Metre * delta;
		var hit = Sweep( step );
		if ( hit.Hit || hit.StartedSolid || to.Length < 1.1f * Space.Metre || age >= move.Until )
		{
			ram = true;
			GoOff( move.Damage, move.Radius, move.Push, "Play_Operator_DeathExplosion" );
			Health = 0;
			return;
		}
		WorldPosition += step;
	}

	bool ram;

	// ---- Helping people

	/// <summary>It has better things to do.</summary>
	bool Busy => Stunned || dying || Mood != TyphonMood.Idle || Action is not null && current?.Kind != MoveKind.Show || grudge.IsValid() && !grudgeEnds;

	bool Serves => Faction == Factions.Ally;

	private protected override IPressable.Tooltip? Offer( GameObject player )
	{
		if ( !Serves || Stunned || dying || current?.Kind == MoveKind.Scan )
			return null;
		if ( Stage == RobotStage.Disabled )
			return new IPressable.Tooltip( "Repair", "build", $"Get this {Kind.Title} working properly again" );
		return Kind.Help switch
		{
			RobotHelp.Health => new IPressable.Tooltip( "Have it treat you", "medical_services", "Restores your health" ),
			RobotHelp.Suit => new IPressable.Tooltip( "Have it repair your suit", "build", "Restores your armor" ),
			RobotHelp.Both => new IPressable.Tooltip( "Have it look you over", "psychology", "Restores half of your health and armor" ),
			_ => new IPressable.Tooltip( "Talk", "chat", Kind.Title ),
		};
	}

	private protected override void Use( GameObject player )
	{
		if ( Stage == RobotStage.Disabled )
		{
			Mend();
			return;
		}
		if ( Busy )
		{
			Say( Bark.ScanFail, true );
			return;
		}
		if ( Kind.Help == RobotHelp.None || !RobotAid.Needs( player, Kind.Help ) )
		{
			// Those with something to say of their own would rather say that
			if ( Game.Random.Float() < 0.5f || !Say( Bark.Fine, true ) )
				_ = Say( Bark.Chat, true ) || Say( Bark.Fine, true ) || Say( Bark.Approach, true ) || Say( Bark.Wander, true );
			TurnFor( player );
			return;
		}
		// The ones with a name have no words for just this
		_ = Say( Bark.ScanStart, true ) || Say( Bark.Chat, true ) || Say( Bark.Approach, true );
		Do( Kind.Find( "scan" ), player );
		EndCurrentSchedule();
	}

	void TurnFor( GameObject player )
	{
		if ( DistanceTo( player ) > 3.2f )
			return;
		Movement?.Stop();
		greetAgain = 0;
		EndCurrentSchedule();
	}

	void ActScan( Move move, float age, float delta )
	{
		if ( !Target.IsValid() || !IsLiveTarget( Target ) || DistanceTo( Target ) > move.Far || Senses.IsValid() && Senses.VisibleHostiles.Count > 0 )
		{
			Say( Bark.ScanFail, true );
			Do( null );
			return;
		}
		TurnTo( Target.WorldPosition, delta );
		// Up and down them, to see what's wrong
		AimAt = Typhon.MiddleOf( Target ) + Vector3.Up * MathF.Sin( age * 1.8f ) * 26;
		Firing = age > 0.5f && age < animator.Length - 0.5f;
		if ( helped || age < animator.Length - 0.4f )
			return;
		helped = true;
		RobotAid.Give( Target, Kind.Help );
		Say( Bark.ScanDone, true );
	}

	// ---- Being hurt

	private protected override void OnHurt( float damage, GameObject by )
	{
		recentDamage = lastHit > 1.5f ? damage : recentDamage + damage;
		lastHit = 0;
		if ( Stunned || current is { Kind: MoveKind.Ram } )
			return;

		// Enough at once and it reels, away from where that came from
		if ( !steady || recentDamage < MathF.Max( MaxHealth * 0.2f, 14 ) )
		{
			// Otherwise it slips out of the way now and then
			if ( !dodgeAgain || !by.IsValid() || Action is not null || Flying is not { } flying )
				return;
			dodgeAgain = 5;
			if ( Game.Random.Float() < 0.25f )
				flying.Velocity += (by.WorldPosition - WorldPosition).WithZ( 0 ).Normal.Cross( Vector3.Up ) * (Game.Random.Float() < 0.5f ? -1 : 1) * 6 * Space.Metre;
			return;
		}
		recentDamage = 0;
		steady = Game.Random.Float( 3, 6 );
		var from = by.IsValid() ? (by.WorldPosition - WorldPosition).WithZ( 0 ).Normal : WorldRotation.Forward;
		float ahead = from.Dot( WorldRotation.Forward ), left = from.Dot( WorldRotation.Left );
		Interrupt( Kind.Rig.Staggers[MathF.Abs( ahead ) > MathF.Abs( left ) ? (ahead > 0 ? 0 : 1) : left > 0 ? 2 : 3] );
	}

	void Interrupt( Move move )
	{
		Movement?.Stop();
		Do( move );
		EndCurrentSchedule();
	}

	private protected override void OnStun() => Interrupt( Kind.Find( "stunned" ) );

	private protected override void OnWake()
	{
		if ( current?.Name == "stunned" )
			Do( null );
	}

	internal override void Take( Typhon master )
	{
		if ( Kind.Falls is not { } falls || RobotKind.Get( falls ) is not { } corrupted )
			return;
		// For good: this isn't something that wears off
		float left = Health / MathF.Max( MaxHealth, 1 );
		KindId = falls;
		DisplayName = corrupted.Title;
		MaxHealth = corrupted.Health;
		Health = MathF.Max( corrupted.Health * left, 1 );
		noticed.Clear();
		base.Take( master );
		// Its mind goes first
		Interrupt( Kind.Find( "dazed" ) );
		dazed = 2.5f;
	}

	TimeUntil dazed;

	internal override void Shove( Vector3 velocity )
	{
		// It's quick to right itself, and isn't thrown up into the sky
		if ( Flying is { } flying && !dying )
			flying.Velocity += (velocity * Math.Clamp( 60 / Kind.Mass, 0, 1.5f )).WithZ( Math.Clamp( velocity.z * 0.3f, -80, 80 ) );
	}

	// ---- The end of it

	protected override bool BeginDeathSequence( IDamageable.DeathEvent death )
	{
		dying = true;
		Firing = false;
		// It has gone off already
		if ( ram || !Ready )
			return false;
		Say( Bark.Death, true );
		Cry( true );
		Movement?.Stop();
		return Do( Kind.Rig.Deaths[0] );
	}

	void Perish()
	{
		gone = true;
		GoOff( 15, 4, 6, "Play_Operator_DeathExplosion" );
		FinishDeath();
	}

	// ---- How it looks

	/// <summary>How far it tilts to aim. Only a laser is fixed to where it looks.</summary>
	float MostLean => current is { Kind: MoveKind.Beam } ? 50 : 25;

	float lean, roll, turning, previousYaw;
	readonly float phase = Game.Random.Float( 0, 10 );

	private protected override void Show( float delta )
	{
		animator.Mood = Kind.Side == RobotSide.Corrupted ? RobotRigs.Twisted : Mood != TyphonMood.Idle || Kind.Side == RobotSide.Foe || current?.Kind == MoveKind.Scan ? RobotRigs.Alert : -1;
		animator.Update( delta, Speed );

		// It leans into where it goes and turns, or toward what it aims at
		float yaw = WorldRotation.Yaw();
		float turn = delta > 0 ? MathX.DeltaDegrees( previousYaw, yaw ) / delta : 0;
		previousYaw = yaw;
		turning = MathX.Lerp( turning, Math.Clamp( turn, -200, 200 ), Math.Clamp( delta * 4, 0, 1 ) );
		float ahead = Velocity.Dot( WorldRotation.Forward ) / (Kind.RunSpeed * Space.Metre);
		float wanted = Math.Clamp( ahead, -1, 1 ) * 7;
		if ( Firing || current is { Kind: MoveKind.Beam or MoveKind.Ram } )
		{
			var to = AimAt - Middle;
			wanted = to.Length > 1 ? Math.Clamp( -MathX.RadianToDegree( MathF.Atan2( to.z, MathF.Max( to.WithZ( 0 ).Length, 20 ) ) ), -MostLean, MostLean ) : 0;
		}
		// One that works itself up draws back first
		if ( current is { Kind: MoveKind.Ram } ramming )
			wanted = animator.Age < ramming.From ? -14 * MathF.Min( animator.Age, 1 ) : wanted + 12;
		lean = MathX.Lerp( lean, wanted, Math.Clamp( delta * 6, 0, 1 ) );
		roll = MathX.Lerp( roll, Math.Clamp( -turning * 0.07f - Velocity.Dot( WorldRotation.Right ) * 0.05f, -14, 14 ), Math.Clamp( delta * 5, 0, 1 ) );

		float shake = Stage == RobotStage.Disabled || IsCorrupted ? 1 : 0;
		if ( current is { Kind: MoveKind.Ram } && animator.Age < current.From )
			shake += animator.Age * 1.5f;
		var tilt = Rotation.From( lean + shake * 1.5f * MathF.Sin( Time.Now * 23 + phase ), 0, roll + shake * 2 * MathF.Sin( Time.Now * 17 + phase * 3 ) );
		// About its middle, and not about where its model begins
		var pivot = Vector3.Up * 0.5f * Space.Metre;
		float bob = MathF.Sin( (Time.Now + phase) * 2.4f ) * 1.1f + MathF.Sin( (Time.Now + phase) * 1.1f ) * 0.8f;
		Renderer.LocalPosition = Vector3.Up * (Kind.Lift * Space.Metre + bob) + pivot - tilt * pivot;
		Renderer.LocalRotation = tilt;
	}
}
