using System;
using Sandbox;
using Sandbox.Npcs;
using Sandbox.Npcs.Layers;
using Sandbox.Npcs.Schedules;
using Sandbox.Npcs.Tasks;

namespace Prey;

/// <summary>Stays where they are for a moment.</summary>
public sealed class PersonRestSchedule : BaseSchedule
{
	protected override void OnStart() => AddTask( new WaitTask( 0.4f ) );
}

/// <summary>Waits until what they're doing is over.</summary>
public sealed class PersonMoveSchedule : BaseSchedule
{
	sealed class Wait : BaseTask
	{
		protected override void OnStart() => Npc.Movement?.Stop();
		protected override TaskResult OnUpdate() => Npc is Person { Action: null, Stuck: false } ? TaskResult.Success : TaskResult.Running;
	}

	public override int Priority => 45;
	public override bool Interruptible => false;
	protected override void OnStart() => AddTask( new Wait() );
}

/// <summary>Goes for a few steps, not far from where they belong.</summary>
public sealed class PersonStrollSchedule : BaseSchedule
{
	public Vector3 Around { get; set; }

	protected override void OnStart()
	{
		if ( Npc.Movement is not { } movement )
			return;
		var to = Around + (Vector3.Random.WithZ( 0 ).Normal * Game.Random.Float( 60, 260 ));
		AddTask( new MoveToTask( movement.ProjectPoint( to ) ?? Around, 20 ) { Speed = movement.WalkSpeed } );
		AddTask( new WaitTask( Game.Random.Float( 1, 4 ) ) );
	}
}

/// <summary>Runs from someone, to wherever is farther from them.</summary>
public sealed class PersonFleeSchedule : BaseSchedule
{
	public GameObject From { get; set; }
	public override int Priority => 40;
	public override bool Interruptible => false;

	protected override void OnStart()
	{
		if ( !From.IsValid() || Npc.Movement is not { } movement )
			return;
		var here = Npc.WorldPosition;
		var away = (here - From.WorldPosition).WithZ( 0 ).Normal;
		var best = here;
		float most = float.MinValue;
		// Of a few ways out, the one that gets them the farthest
		for ( int i = 0; i < 7; i++ )
		{
			var to = here + Rotation.FromYaw( (i + 1) / 2 * 30 * (i % 2 == 0 ? 1 : -1) + Game.Random.Float( -10, 10 ) ) * away * Game.Random.Float( 350, 650 );
			if ( movement.ProjectPoint( to ) is not { } able )
				continue;
			float worth = able.Distance( From.WorldPosition ) + able.Distance( here ) * 0.3f - i * 15;
			if ( worth > most )
				(best, most) = (able, worth);
		}
		if ( best.Distance( here ) < 60 )
		{
			AddTask( new WaitTask( 0.3f ) );
			return;
		}
		AddTask( new MoveToTask( best, 30 ) { Speed = movement.RunSpeed } );
	}

	protected override bool ShouldCancel() => !From.IsValid();
}

/// <summary>Gets down and hopes for the best.</summary>
public sealed class PersonCowerSchedule : BaseSchedule
{
	public GameObject From { get; set; }
	public override int Priority => 40;
	public override bool Interruptible => false;

	sealed class Hide( GameObject from ) : BaseTask
	{
		TimeSince age;
		readonly float lasts = Game.Random.Float( 4, 7 );

		protected override void OnStart()
		{
			age = 0;
			Npc.Movement?.Stop();
		}

		protected override TaskResult OnUpdate()
			=> age > lasts || !from.IsValid() || age > 1.2f && from.WorldPosition.Distance( Npc.WorldPosition ) < 3 * Space.Metre ? TaskResult.Success : TaskResult.Running;
	}

	protected override void OnStart() => AddTask( new Hide( From ) );
}
