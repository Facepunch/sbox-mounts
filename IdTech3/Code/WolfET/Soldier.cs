using Sandbox.Animation;
using Sandbox.Npcs;
using Sandbox.Npcs.Layers;
using Sandbox.Npcs.Schedules;

namespace IdTech3;

[Library( "wolfet_soldier" )]
public sealed class Soldier : BaseNpc
{
	[Property] public string AnimationGraph { get; set; }
	[Sync( SyncFlags.FromHost )] bool Dying { get; set; }
	TimeUntil finishDeath;
	GameObject attacker;

	protected override void OnStart()
	{
		base.OnStart();
		Renderer.Animation.Graph = Graph.Load( AnimationGraph );
	}

	protected override void OnUpdate()
	{
		base.OnUpdate();
		if ( Dying && Networking.IsHost && finishDeath )
		{
			FinishDeath();
			return;
		}
		if ( !Renderer.IsValid() || !Renderer.Animation.IsValid ) return;
		Renderer.Animation.Parameters.Set( "speed", Animation.MoveVelocity.WithZ( 0 ).Length );
		Renderer.Animation.Parameters.Set( "dying", Dying );
	}

	protected override BaseSchedule SelectSchedule()
	{
		var threat = attacker.IsValid() ? attacker : Senses?.FindNearestVisible( Disposition.Hostile );
		attacker = null;
		if ( !threat.IsValid() ) return GetSchedule<WanderSchedule>();
		var flee = GetSchedule<FleeSchedule>();
		flee.Source = threat;
		return flee;
	}

	protected override void SetupRelationships()
	{
		base.SetupRelationships();
		SetRelationship( Faction == "wolfet_axis" ? "wolfet_allied" : "wolfet_axis", Disposition.Hostile );
	}

	protected override void OnDamaged( IDamageable.DamageEvent e )
	{
		attacker = e.Instigator;
		EndCurrentSchedule();
	}

	protected override bool BeginDeathSequence( IDamageable.DeathEvent death )
	{
		Dying = true;
		finishDeath = SoldierGraph.DeathSeconds;
		return true;
	}

	protected override GameObject CreateRagdoll() => null;
}

sealed class SoldierGraph( GameData game ) : ResourceLoader<IdTech3Mount>
{
	internal const string ResourceName = MdxBank.Body + "/npc";
	// death_machinegun_1 has 32 frames at 20 fps.
	internal const float DeathSeconds = 31f / 20f;
	protected override object Load()
	{
		var builder = new GraphBuilder().WithSkeleton( Skeleton.Load( game.ResourcePath( MdxBank.Body, ".skel" ) ) );
		GraphBuilder.Node Clip( string name, bool loop = true ) => builder.Clip(
			Sandbox.Animation.Clip.Load( game.ResourcePath( $"{MdxBank.Body}/{name}", ".anim" ) ),
			new() { Looping = loop, SampleRootMotion = false } );
		var speed = builder.FloatParameter( "speed" );
		var dying = builder.BoolParameter( "dying" );
		var locomotion = builder.BlendSpace( speed )
			.Add( 0, Clip( "relaxed_idle_no" ) ).Add( 100, Clip( "relaxed_walk_no" ) ).Add( 240, Clip( "alert_run_no" ) );
		return builder.Create( builder.Selector().Add( Clip( "death_machinegun_1", false ), dying )
			.Add( locomotion, builder.Constant( true ) ), Path );
	}
}
