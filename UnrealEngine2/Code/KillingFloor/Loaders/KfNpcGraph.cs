using Sandbox;
using Sandbox.Animation;
using Sandbox.Mounting;
using System.Collections.Generic;
using System.Linq;
using UnrealEngine2.KillingFloor.Npcs;

namespace UnrealEngine2.KillingFloor.Loaders;

/// <summary>
/// An animation graph for any Killing Floor character skeleton, built from its own sequences:
/// locomotion blended by the <c>speed</c> parameter (inches per second) between idle, walk and run, and one-shot
/// clips fired by the <c>b_attack</c>, <c>b_hit</c> and <c>b_&lt;special&gt;</c> triggers (see <see cref="Components.KfNpcAnimator"/>).
/// <para>
/// Flinches play on the upper body only, over whatever the legs are doing, as KF does: a second state machine, idle in
/// an off state, layered with the skeleton's <c>upper_body</c> bone mask (from <c>CHR_Spine2</c>) and entered by
/// <c>b_hit_f</c>, <c>b_hit_b</c>, <c>b_hit_l</c> or <c>b_hit_r</c>. <c>b_hit</c> is KF's full-body stun.
/// </para>
/// <para>
/// Zeds that attack on the move (<see cref="NpcAnimations.MovingClips"/>: Scrake, Fleshpound, Gorefast, Bloat) also
/// get <c>b_attack_move</c> or <c>b_bile_move</c> in a layer of their own, masked from KF's <c>FireRootBone</c>
/// (<c>CHR_Spine1</c>).
/// </para>
/// </summary>
internal sealed class KfNpcGraph( string modelPath, NpcAnimations animations ) : ResourceLoader<GameMount>
{
	protected override object Load()
	{
		string model = Host.Url( modelPath );
		bool Has( string name ) => !string.IsNullOrEmpty( name ) && Host.HasSequence( model, name );
		var idleName = Has( animations.Idle ) ? animations.Idle : Has( animations.Walk ) ? animations.Walk : null;
		if ( idleName is null ) return null;

		var builder = new GraphBuilder().WithSkeleton( Skeleton.Load( $"{model}/skeleton.skel" ) );
		GraphBuilder.Node Play( string name, bool loop, GraphBuilder.Node restart = default ) =>
			builder.Clip( Clip.Load( $"{model}/{name}.anim" ), new() { Looping = loop, ResetTime = restart, SampleRootMotion = false } );

		// GraphBuilder needs every control parameter declared before the first node.
		var oneShots = new List<(GraphBuilder.Node Trigger, string[] Clips)>();
		var speed = builder.FloatParameter( "speed", 0, 1000 );
		Declare( "b_attack", animations.Attacks );
		// Attacks on the move (Scrake, Fleshpound, charging Gorefast, Bloat vomit) play on the upper body over the walk
		// (see NpcAnimations.MovingClips).
		var movingShots = new List<(GraphBuilder.Node Trigger, string[] Clips)>();
		if ( HasMaskBone( GameMount.AttackMask ) )
			foreach ( var (trigger, clips) in animations.MovingClips )
				if ( DeclareLayer( $"b_{trigger}", clips, out var node, out var names ) ) movingShots.Add( (node, names) );
		bool attackLayer = movingShots.Count > 0;
		Declare( "b_hit", animations.Hits );
		foreach ( var (trigger, clip) in animations.Specials ) Declare( $"b_{trigger}", [clip] );
		// Upper-body flinches, only where the skeleton has the mask.
		bool masked = HasMaskBone( GameMount.UpperBodyMask );
		var flinches = new List<(GraphBuilder.Node Trigger, string Clip)>();
		if ( masked )
		{
			string[] directions = ["f", "b", "l", "r"];
			for ( int i = 0; i < directions.Length && i < animations.DirectionalHits.Length; i++ )
				if ( Has( animations.DirectionalHits[i] ) ) flinches.Add( (builder.BoolParameter( $"b_hit_{directions[i]}" ), animations.DirectionalHits[i]) );
		}

		var locomotion = Locomotion( idleName, animations.Walk, animations.Run );

		var machine = builder.StateMachine();
		var moving = machine.AddState( locomotion );
		var fade = new GraphBuilder.TransitionSettings { Duration = 0.15f };
		foreach ( var (trigger, names) in oneShots )
		{
			var state = machine.AddState( OneOf( names, trigger ) );
			machine.AddTransition( moving, state, trigger, fade );
			machine.AddTransition( state, moving, machine.Completed( state ), fade );
		}
		if ( flinches.Count == 0 && !attackLayer ) return builder.Create( machine.Build(), Path );
		var layers = builder.Layers( machine.Build() );

		if ( attackLayer )
		{
			// Off until b_attack_move (or b_bile_move), then one KF clip from CHR_Spine1 up, then off again.
			var attackMask = builder.BoneMask( GameMount.AttackMask );
			var swing = builder.StateMachine();
			var rest = swing.AddOffState( [], [], [] );
			foreach ( var (attackTrigger, attackClips) in movingShots )
			{
				var pose = attackClips.Length == 1 ? Play( attackClips[0], false, attackTrigger )
					: builder.ClipVariation( builder.RandomFloat( 0, attackClips.Length ), attackClips.Select( n => (Play( n, false, attackTrigger ), 1) ).ToArray() );
				var swinging = swing.AddState( pose, new GraphBuilder.StateMachineBuilder.StateSettings { LayerBoneMask = attackMask } );
				swing.AddTransition( rest, swinging, attackTrigger, fade );
				swing.AddTransition( swinging, rest, swing.Completed( swinging ), new GraphBuilder.TransitionSettings { Duration = 0.2f } );
			}
			layers.AddLayer( swing, new GraphBuilder.LayerSettings { BlendMode = GraphBuilder.LayerBlendMode.Overlay, BoneMask = attackMask } );
		}
		if ( flinches.Count == 0 ) return builder.Create( layers, Path );

		var mask = builder.BoneMask( GameMount.UpperBodyMask );
		var upper = builder.StateMachine();
		var off = upper.AddOffState( [], [], [] );
		var flinchStates = flinches.Select( f => (f.Trigger, State: upper.AddState( Play( f.Clip, false, f.Trigger ), new GraphBuilder.StateMachineBuilder.StateSettings { LayerBoneMask = mask } )) ).ToList();
		var quick = new GraphBuilder.TransitionSettings { Duration = 0.08f };
		foreach ( var (trigger, state) in flinchStates )
		{
			upper.AddTransition( off, state, trigger, quick );
			upper.AddTransition( state, off, upper.Completed( state ), new GraphBuilder.TransitionSettings { Duration = 0.2f } );
			// A new hit from another side interrupts the current flinch.
			foreach ( var (_, other) in flinchStates ) if ( other != state ) upper.AddTransition( other, state, trigger, quick );
		}
		layers.AddLayer( upper, new GraphBuilder.LayerSettings { BlendMode = GraphBuilder.LayerBlendMode.Overlay, BoneMask = mask } );
		return builder.Create( layers, Path );

		GraphBuilder.Node Locomotion( string idle, string walk, string run )
		{
			var blend = builder.BlendSpace( speed ).Add( 0, Play( idle, true ) );
			if ( Has( walk ) ) blend = blend.Add( animations.WalkSpeed, Play( walk, true ) );
			if ( Has( run ) ) blend = blend.Add( animations.RunSpeed, Play( run, true ) );
			return blend;
		}

		// One clip, or a random one of several, restarted by the trigger.
		GraphBuilder.Node OneOf( string[] names, GraphBuilder.Node trigger ) => names.Length == 1 ? Play( names[0], false, trigger )
			: builder.ClipVariation( builder.RandomFloat( 0, names.Length ), names.Select( n => (Play( n, false, trigger ), 1) ).ToArray() );

		// Masks are on the generated skeleton (see GameMount.BoneMasks), so check for their bones.
		bool HasMaskBone( string mask ) => Host.BoneMasks.TryGetValue( mask, out var bone ) && Model.Load( model )?.Bones.HasBone( bone ) == true;

		bool DeclareLayer( string parameter, IEnumerable<string> clips, out GraphBuilder.Node trigger, out string[] names )
		{
			names = clips.Where( Has ).Distinct().ToArray();
			trigger = names.Length > 0 ? builder.BoolParameter( parameter ) : default;
			return names.Length > 0;
		}

		void Declare( string parameter, IEnumerable<string> clips )
		{
			var names = clips.Where( Has ).Distinct().ToArray();
			if ( names.Length > 0 ) oneShots.Add( (builder.BoolParameter( parameter ), names) );
		}
	}
}
