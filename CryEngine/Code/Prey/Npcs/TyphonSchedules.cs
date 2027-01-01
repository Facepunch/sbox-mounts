using System;
using System.Linq;
using Sandbox;
using Sandbox.Npcs;
using Sandbox.Npcs.Schedules;
using Sandbox.Npcs.Tasks;

namespace Prey;

/// <summary>Stays where it is for a moment.</summary>
public sealed class TyphonRestSchedule : BaseSchedule
{
	protected override void OnStart() => AddTask( new WaitTask( 0.3f ) );
}

/// <summary>Finishes the move it's in the middle of, such as being knocked about.</summary>
public sealed class TyphonMoveSchedule : BaseSchedule
{
	public override int Priority => 40;
	public override bool Interruptible => false;
	protected override void OnStart() => AddTask( new TyphonMoveTask( null, null ) );
}

/// <summary>Goes after someone, and does whatever it can to them from where it has got to.</summary>
public sealed class TyphonFightSchedule : BaseSchedule
{
	public GameObject Target { get; set; }
	public override int Priority => 30;
	public override bool Interruptible => false;

	protected override void OnStart()
	{
		var npc = (Typhon)Npc;
		if ( !Target.IsValid() )
			return;

		float distance = npc.DistanceTo( Target );
		if ( npc.Notices( Target ) && npc.Kind.Rig.Notice is { } notice && distance > 4 && Game.Random.Float() < 0.7f )
		{
			AddTask( new TyphonMoveTask( notice, Target ) );
			return;
		}

		if ( npc.PickMove( Target ) is { } move )
		{
			AddTask( new TyphonMoveTask( move, Target ) );
			// In, and out again
			if ( npc.Kind.Darts && move.Kind == MoveKind.Strike && Game.Random.Float() < 0.5f )
				AddTask( new TyphonSlipTask() );
		}
		else if ( npc.Kind.Darts )
			AddTask( new TyphonDartTask( Target ) );
		else
			AddTask( new TyphonChaseTask( Target ) );
	}
}

/// <summary>Does a move, or waits for the one it's in to be over.</summary>
public sealed class TyphonMoveTask : BaseTask
{
	readonly Move move;
	readonly GameObject target;

	/// <summary>It has better things to do once it sees someone.</summary>
	public bool Calm { get; set; }

	internal TyphonMoveTask( Move move, GameObject target ) => (this.move, this.target) = (move, target);

	protected override void OnStart()
	{
		if ( move is not null )
			((Typhon)Npc).Do( move, target );
	}

	protected override TaskResult OnUpdate()
	{
		var npc = (Typhon)Npc;
		if ( Calm && npc.Action == move?.Name && npc.Senses.IsValid() && npc.Senses.VisibleHostiles.Count > 0 )
			npc.Do( null );
		return npc.Action is null ? TaskResult.Success : TaskResult.Running;
	}
}

/// <summary>Gets away from whom it has just struck at, if there's room.</summary>
public sealed class TyphonSlipTask : BaseTask
{
	protected override void OnStart()
	{
		var npc = (Typhon)Npc;
		if ( npc.Action is null && npc.Slip( "dodge_back", "dodge_back_b", "dodge_left", "step_back" ) is { } slip )
			npc.Do( slip );
	}

	protected override TaskResult OnUpdate() => ((Typhon)Npc).Action is null ? TaskResult.Success : TaskResult.Running;
}

/// <summary>Follows someone, as near as it wants to be, until there's something it can do to them.</summary>
public sealed class TyphonChaseTask( GameObject target ) : BaseTask
{
	TimeSince started, moved;
	float side;

	protected override void OnStart()
	{
		started = 0;
		moved = 10;
		side = Game.Random.Float() < 0.5f ? -1 : 1;
	}

	protected override TaskResult OnUpdate()
	{
		var npc = (Typhon)Npc;
		if ( !target.IsValid() || !BaseNpc.IsLiveTarget( target ) )
			return TaskResult.Failed;
		if ( npc.Kind.Suicidal && npc.DistanceTo( target ) < npc.Kind.Moves[0].Far )
		{
			npc.Explode( npc.Kind.Moves[0], npc.Middle, npc.GameObject );
			return TaskResult.Success;
		}
		if ( started > 0.15f && npc.PickMove( target ) is not null || npc.WantsMind )
			return TaskResult.Success;
		if ( started > 5 )
			return TaskResult.Success;
		if ( npc.Kind.Gait == Gait.Still || npc.Movement is not { } movement )
		{
			npc.Face( target, Time.Delta );
			return started > 1 ? TaskResult.Success : TaskResult.Running;
		}
		if ( npc.IsAirborne )
			return TaskResult.Running;

		float distance = npc.DistanceTo( target ), wanted = npc.Kind.Distance;
		if ( distance <= wanted * 1.1f )
		{
			npc.Face( target, Time.Delta );
			if ( wanted < 5 || moved < 1.6f )
				return TaskResult.Running;
			// One that fights from afar doesn't stay in one place, and gives ground to who comes close
			moved = 0;
			var away = (npc.WorldPosition - target.WorldPosition).WithZ( 0 ).Normal;
			var aside = away.Cross( Vector3.Up ) * side;
			var to = npc.WorldPosition + (away * (distance < wanted * 0.6f ? 3 : 0) + aside * 3) * Space.Metre;
			movement.MoveTo( npc.Kind.Gait == Gait.Hover ? npc.Below( to ) : movement.ProjectPoint( to ) ?? to, 20, distance < wanted * 0.5f ? movement.RunSpeed : movement.WalkSpeed, target );
			return TaskResult.Running;
		}

		if ( moved > 0.25f )
		{
			moved = 0;
			movement.MoveTo( target.WorldPosition, wanted * 0.85f * Space.Metre, movement.RunSpeed, npc.Kind.Gait == Gait.Hover ? target : null );
		}
		return TaskResult.Running;
	}

	protected override void OnEnd() => Npc.Movement?.Stop();
}

/// <summary>Goes somewhere and becomes a thing there.</summary>
public sealed class TyphonSneakSchedule : BaseSchedule
{
	public Vector3 Spot { get; set; }
	public string Model { get; set; }
	public Color Tint { get; set; }
	public GameObject Foe { get; set; }
	public override int Priority => 35;
	public override bool Interruptible => false;

	protected override void OnStart()
	{
		var npc = (Typhon)Npc;
		var (spot, foe) = (Spot, Foe);
		AddTask( new TyphonGoTask( () => spot, 0.6f, foe.IsValid() ) { Longest = 5, Gives = true, Calm = !foe.IsValid() } );
		AddTask( new TyphonDoTask( () =>
		{
			// Not in front of who's right behind it
			if ( !foe.IsValid() || npc.DistanceTo( foe ) > 4 )
				npc.HideAs( Model, Tint );
		} ) );
	}
}

/// <summary>Is a thing, until someone comes close.</summary>
public sealed class TyphonLurkSchedule : BaseSchedule
{
	public override int Priority => 40;
	public override bool Interruptible => false;
	protected override void OnStart() => AddTask( new TyphonLurkTask() );
}

public sealed class TyphonLurkTask : BaseTask
{
	TimeSince looked;
	protected override void OnStart() => Npc.Movement?.Stop();

	protected override TaskResult OnUpdate()
	{
		if ( looked < 0.1f )
			return TaskResult.Running;
		looked = 0;
		return ((Typhon)Npc).Lurk() ? TaskResult.Running : TaskResult.Success;
	}
}

/// <summary>Does something to one who isn't whom it fights, such as a body, from as near as that takes.</summary>
public sealed class TyphonCastSchedule : BaseSchedule
{
	internal Move Move { get; set; }
	public GameObject Target { get; set; }
	public override int Priority => 35;
	public override bool Interruptible => false;

	protected override void OnStart()
	{
		var (move, target) = (Move, Target);
		if ( move.Kind == MoveKind.Feed )
			AddTask( new TyphonGoTask( () => target.IsValid() ? TyphonFeast.HeadOf( target ) : null, move.Far, true ) { Longest = 8, Calm = true } );
		if ( move.Kind == MoveKind.Raise )
			AddTask( new TyphonGoTask( () => target.IsValid() ? TyphonGenesis.MiddleOf( target ) : null, move.Far * 0.9f, true ) { Longest = 12 } );
		if ( move.Kind == MoveKind.Control )
			AddTask( new TyphonSeekTask( target, move.Far * 0.85f ) );
		AddTask( new TyphonMoveTask( move, target ) );
	}
}

/// <summary>Goes to someone until it has them in sight and near enough, to take their mind.</summary>
public sealed class TyphonSeekTask( GameObject target, float near ) : BaseTask
{
	TimeSince started, moved;

	protected override void OnStart()
	{
		started = 0;
		moved = 10;
	}

	protected override TaskResult OnUpdate()
	{
		var npc = (Typhon)Npc;
		// They may have died, or be somebody else's by now
		if ( !npc.CanTake( target ) || started > 12 || npc.Movement is not { } movement )
		{
			npc.GivesUpMind();
			return TaskResult.Failed;
		}
		if ( npc.DistanceTo( target ) < near && npc.Sees( target ) )
			return TaskResult.Success;
		if ( !npc.IsAirborne && moved > 0.3f )
		{
			moved = 0;
			movement.MoveTo( target.WorldPosition, 4 * Space.Metre, movement.RunSpeed, npc.Kind.Gait == Gait.Hover ? target : null );
		}
		return TaskResult.Running;
	}

	protected override void OnEnd() => Npc.Movement?.Stop();
}

/// <summary>Does one thing, at once.</summary>
public sealed class TyphonDoTask( Action what ) : BaseTask
{
	protected override void OnStart() => what();
	protected override TaskResult OnUpdate() => TaskResult.Success;
}

/// <summary>Goes to a place, which may move.</summary>
public sealed class TyphonGoTask( Func<Vector3?> where, float near, bool fast ) : BaseTask
{
	/// <summary>Seconds that it tries for, and whether it makes do with where it has got to by then.</summary>
	public float Longest { get; set; } = 8;
	public bool Gives { get; set; }

	/// <summary>It has better things to do once it sees someone.</summary>
	public bool Calm { get; set; }

	/// <summary>In metres per second, when it's neither a walk nor a run.</summary>
	public float? Speed { get; set; }

	TimeSince started, moved;

	protected override void OnStart()
	{
		started = 0;
		moved = 10;
	}

	protected override TaskResult OnUpdate()
	{
		var npc = (Typhon)Npc;
		if ( where() is not { } to || npc.Movement is not { } movement )
			return TaskResult.Failed;
		if ( (npc.WorldPosition - to).WithZ( 0 ).Length < near * Space.Metre )
			return TaskResult.Success;
		if ( started > Longest || started > 1 && !Gives && movement.Status == Sandbox.Npcs.Layers.MovementLayer.MovementStatus.Failed )
			return Gives ? TaskResult.Success : TaskResult.Failed;
		if ( Calm && npc.Senses.IsValid() && npc.Senses.VisibleHostiles.Count > 0 )
			return TaskResult.Failed;
		if ( moved > 0.3f )
		{
			moved = 0;
			movement.MoveTo( npc.Kind.Gait == Gait.Hover ? npc.Below( to ) : to, near * 0.6f * Space.Metre, Speed is { } its ? its * Space.Metre : fast ? movement.RunSpeed : movement.WalkSpeed );
		}
		return TaskResult.Running;
	}

	protected override void OnEnd() => Npc.Movement?.Stop();
}

public sealed partial class Typhon
{
	/// <summary>How far off someone is, in metres, from the outside of it.</summary>
	internal float DistanceTo( GameObject target )
	{
		var to = target.WorldPosition - WorldPosition;
		// Something that hovers has to come down on people, but not to be right on top of them
		return (Kind.Suicidal ? (MiddleOf( target ) - Middle).Length : MathF.Max( to.WithZ( 0 ).Length, MathF.Abs( to.z ) * 0.8f )) / Space.Metre - Math.Min( Kind.Radius * 0.5f, 0.6f );
	}

	internal void Face( GameObject target, float delta ) => TurnTo( target.WorldPosition, delta );

	/// <summary>A move that would do from here, or null. The more it's worth, the likelier.</summary>
	internal Move PickMove( GameObject target )
	{
		if ( !Ready || Action is not null || IsAirborne || Kind.Suicidal || !target.IsValid() )
			return null;
		if ( Kind.Darts )
			return PlanDart( target );

		float distance = DistanceTo( target );
		bool? clear = null;
		var able = Kind.Moves.Where( x => Stands( x ) && x.Kind is not (MoveKind.Raise or MoveKind.Control or MoveKind.Feed) && Worth( x, target ) > 0 && !(Nulled && IsPower( x )) && distance >= x.Near && distance <= x.Far && Rested( x ) && (x.Far < 4 || (clear ??= Sees( target ))) && CanNow( x ) ).ToArray();
		float pick = Game.Random.Float() * able.Sum( x => Worth( x, target ) );
		foreach ( var move in able )
		{
			pick -= Worth( move, target );
			if ( pick <= 0 )
				return move;
		}
		return null;
	}

	/// <summary>The ground under a place. What hovers goes to a height above that, not above where it already is.</summary>
	internal Vector3 Below( Vector3 at )
	{
		var ground = Scene.Trace.Ray( at + Vector3.Up * 20, at - Vector3.Up * 3000 ).IgnoreGameObjectHierarchy( GameObject ).WithoutTags( "trigger", "player", "npc" ).IgnoreDynamic().Run();
		// Over nothing at all it stays as high as it is, and doesn't climb forever
		return ground.Hit ? ground.HitPosition : at - Vector3.Up * Kind.Hover * Space.Metre;
	}

	/// <summary>Nothing solid is between it and someone.</summary>
	internal bool Sees( GameObject target )
	{
		var trace = Scene.Trace.Ray( WorldPosition + Vector3.Up * EyeHeight, MiddleOf( target ) ).IgnoreGameObjectHierarchy( GameObject )
			.IgnoreGameObjectHierarchy( target ).WithoutTags( "trigger", "npc", "player" ).IgnoreDynamic().Run();
		return !trace.Hit;
	}
}
