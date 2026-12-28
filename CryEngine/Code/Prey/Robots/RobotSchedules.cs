using System;
using Sandbox;
using Sandbox.Npcs;
using Sandbox.Npcs.Layers;
using Sandbox.Npcs.Schedules;
using Sandbox.Npcs.Tasks;

namespace Prey;

/// <summary>Stays where it is for a moment.</summary>
public sealed class RobotRestSchedule : BaseSchedule
{
	protected override void OnStart() => AddTask( new WaitTask( 0.3f ) );
}

/// <summary>Finishes the move it's in the middle of.</summary>
public sealed class RobotMoveSchedule : BaseSchedule
{
	public override int Priority => 40;
	public override bool Interruptible => false;
	protected override void OnStart() => AddTask( new RobotMoveTask( null, null ) );
}

/// <summary>Does a move, or waits for the one it's in to be over.</summary>
public sealed class RobotMoveTask : BaseTask
{
	readonly Move move;
	readonly GameObject target;

	internal RobotMoveTask( Move move, GameObject target ) => (this.move, this.target) = (move, target);

	protected override void OnStart()
	{
		if ( move is not null )
			((Robot)Npc).Do( move, target );
	}

	protected override TaskResult OnUpdate() => ((Robot)Npc).Action is null ? TaskResult.Success : TaskResult.Running;
}

/// <summary>Goes after someone, and does whatever it can to them from where it has got to.</summary>
public sealed class RobotFightSchedule : BaseSchedule
{
	public GameObject Target { get; set; }
	public override int Priority => 30;
	public override bool Interruptible => false;

	protected override void OnStart()
	{
		var npc = (RobotOperator)Npc;
		if ( !Target.IsValid() )
			return;
		if ( npc.Notices( Target ) )
			npc.Say( Bark.Notice, true );
		if ( npc.PickMove( Target ) is { } move )
			AddTask( new RobotMoveTask( move, Target ) );
		else
			AddTask( new RobotChaseTask( Target ) );
	}
}

/// <summary>Keeps as far from someone as it likes to, and goes around them, until there's something it can do to them.</summary>
public sealed class RobotChaseTask( GameObject target ) : BaseTask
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
		var npc = (RobotOperator)Npc;
		if ( !target.IsValid() || !BaseNpc.IsLiveTarget( target ) || npc.Flying is not { } flying )
			return TaskResult.Failed;
		if ( started > 0.4f && npc.PickMove( target ) is not null || started > 4 )
			return TaskResult.Success;

		float distance = npc.DistanceTo( target ), closest = npc.Kind.Closest, farthest = npc.Kind.Farthest;
		bool sees = npc.Sees( target );
		if ( distance > farthest || !sees )
		{
			if ( moved > 0.25f )
			{
				moved = 0;
				flying.MoveTo( npc.Below( target.WorldPosition ), sees ? (closest + farthest) / 2 * Space.Metre : 40, flying.RunSpeed, target );
			}
			return TaskResult.Running;
		}

		npc.TurnTo( target.WorldPosition, Time.Delta );
		if ( moved > (distance < closest * 0.8f ? 0.6f : 1.6f) )
		{
			// It gives ground to who comes close, and doesn't stay in one place
			moved = 0;
			if ( Game.Random.Float() < 0.3f )
				side = -side;
			var away = (npc.WorldPosition - target.WorldPosition).WithZ( 0 ).Normal;
			var to = npc.WorldPosition + (away * (distance < closest ? closest - distance + 1 : 0) + away.Cross( Vector3.Up ) * side * Game.Random.Float( 1.5f, 3 )) * Space.Metre;
			flying.MoveTo( npc.Below( to ), 20, distance < closest * 0.7f ? flying.RunSpeed : flying.WalkSpeed * 1.3f, target );
		}
		return TaskResult.Running;
	}

	protected override void OnEnd() => Npc.Movement?.Stop();
}

/// <summary>Has a look where it last saw someone, and gives up.</summary>
public sealed class RobotSearchSchedule : BaseSchedule
{
	public Vector3 Spot { get; set; }
	public override int Priority => 20;

	protected override void OnStart()
	{
		var npc = (RobotOperator)Npc;
		_ = npc.Say( Bark.Lost ) || npc.Say( Bark.Suspicious );
		AddTask( new RobotSearchTask( Spot ) );
	}
}

public sealed class RobotSearchTask( Vector3 spot ) : BaseTask
{
	TimeSince started, arrived;
	bool there;
	float way;

	protected override void OnStart()
	{
		var npc = (RobotOperator)Npc;
		started = 0;
		way = Game.Random.Float() < 0.5f ? -1 : 1;
		npc.Flying?.MoveTo( npc.Below( spot ), 50, npc.Flying.RunSpeed * 0.7f );
	}

	protected override TaskResult OnUpdate()
	{
		var npc = (RobotOperator)Npc;
		if ( npc.Senses.IsValid() && npc.Senses.VisibleHostiles.Count > 0 || npc.Flying is not { } flying )
			return TaskResult.Success;
		if ( !there )
		{
			if ( started < 5 && flying.Status == MovementLayer.MovementStatus.Moving )
				return TaskResult.Running;
			there = true;
			arrived = 0;
			flying.Stop();
			npc.Say( Bark.Search );
		}
		// All around
		npc.WorldRotation *= Rotation.FromYaw( way * 75 * Time.Delta );
		if ( arrived < 4.5f )
			return TaskResult.Running;
		npc.Say( Bark.GaveUp );
		return TaskResult.Success;
	}

	protected override void OnEnd() => Npc.Movement?.Stop();
}

/// <summary>Turns to someone who has come up to it, and may say something.</summary>
public sealed class RobotGreetSchedule : BaseSchedule
{
	public GameObject Player { get; set; }
	public override int Priority => 10;

	protected override void OnStart()
	{
		((Robot)Npc).Say( Bark.Approach );
		AddTask( new RobotGreetTask( Player ) );
	}
}

public sealed class RobotGreetTask( GameObject player ) : BaseTask
{
	TimeSince started;

	protected override void OnStart()
	{
		started = 0;
		Npc.Movement?.Stop();
	}

	protected override TaskResult OnUpdate()
	{
		var npc = (RobotOperator)Npc;
		if ( !player.IsValid() || started > 4 || npc.DistanceTo( player ) > 5 || npc.Senses.IsValid() && npc.Senses.VisibleHostiles.Count > 0 )
			return TaskResult.Success;
		npc.TurnTo( player.WorldPosition, Time.Delta, 0.6f );
		if ( npc.DistanceTo( player ) < 0.75f )
			npc.Say( Bark.Bump );
		return TaskResult.Running;
	}
}
