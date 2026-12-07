using Sandbox;
using Sandbox.Animation;
using Sandbox.Mounting;
using System.Collections.Generic;
using System.Linq;
using UnrealEngine2.KillingFloor.Weapons;

namespace UnrealEngine2.KillingFloor.Loaders;

/// <summary>
/// Builds a first-person animation graph for one KF weapon from its own sequences. It answers the parameters
/// <see cref="BaseWeaponModel"/> and <see cref="Components.KfWeapon"/> set: <c>b_deploy</c>, <c>b_attack</c>,
/// <c>b_attack2</c>, <c>b_reload</c>, <c>b_reload_finish</c>, <c>ironsights</c>, <c>b_firing</c> (held fire) and, for dual pistols, <c>fire_left</c> (set by
/// <see cref="Components.KfWeaponModel.SetSide"/>). Sequences a weapon doesn't have are skipped, so one builder covers
/// guns, melee weapons, the syringe and the welder.
/// </summary>
internal sealed class KfWeaponViewGraph( WeaponInfo weapon ) : ResourceLoader<GameMount>
{
	protected override object Load()
	{
		string model = Host.Url( weapon.ViewMesh );
		var builder = new GraphBuilder().WithSkeleton( Skeleton.Load( $"{model}/skeleton.skel" ) );
		bool Has( string name ) => !string.IsNullOrEmpty( name ) && Host.HasSequence( model, name );
		string First( params string[] names ) => names.FirstOrDefault( Has );

		var idleName = First( weapon.IdleAnim, "Idle" );
		if ( idleName is null ) return null;
		var deploy = builder.BoolParameter( "b_deploy" );
		var attack = builder.BoolParameter( "b_attack" );
		var attack2 = builder.BoolParameter( "b_attack2" );
		var reload = builder.BoolParameter( "b_reload" );
		var reloadFinish = builder.BoolParameter( "b_reload_finish" );
		var aiming = builder.BoolParameter( "ironsights" );
		var left = builder.BoolParameter( "fire_left" );
		var firing = builder.BoolParameter( "b_firing" );
		var charging = builder.BoolParameter( "b_charging" );

		GraphBuilder.Node Play( string name, bool loop = false, GraphBuilder.Node restart = default ) =>
			builder.Clip( Clip.Load( $"{model}/{name}.anim" ), new() { Looping = loop, ResetTime = restart, SampleRootMotion = false } );

		var machine = builder.StateMachine();
		var fade = new GraphBuilder.TransitionSettings { Duration = 0.1f };
		var idle = machine.AddState( Play( idleName, loop: true ) );
		var aimIdleName = weapon.HasAimingMode ? First( weapon.IdleAimAnim, "Idle_Iron" ) : null;
		GraphBuilder.StateMachineBuilder.State aimIdle = null;
		// States that count as "at the hip" or "aimed" for starting an action. Raising and lowering the sights plays
		// KF's GOTO_Iron / GOTO_Hip clips where the weapon has them.
		var hip = new List<GraphBuilder.StateMachineBuilder.State> { idle };
		var aimed = new List<GraphBuilder.StateMachineBuilder.State>();
		if ( aimIdleName is not null )
		{
			aimIdle = machine.AddState( Play( aimIdleName, loop: true ) );
			aimed.Add( aimIdle );
			if ( First( "GOTO_Iron" ) is { } raiseName )
			{
				var raise = machine.AddState( Play( raiseName ) );
				machine.AddTransition( idle, raise, aiming, fade );
				machine.AddTransition( raise, aimIdle, machine.Completed( raise ), fade );
				machine.AddTransition( raise, idle, builder.Not( aiming ), fade );
				aimed.Add( raise );
			}
			else machine.AddTransition( idle, aimIdle, aiming, fade );
			if ( First( "GOTO_Hip" ) is { } lowerName )
			{
				var lower = machine.AddState( Play( lowerName ) );
				machine.AddTransition( aimIdle, lower, builder.Not( aiming ), fade );
				machine.AddTransition( lower, idle, machine.Completed( lower ), fade );
				machine.AddTransition( lower, aimIdle, aiming, fade );
				hip.Add( lower );
			}
			else machine.AddTransition( aimIdle, idle, builder.Not( aiming ), fade );
		}

		// Every action state, so a reload can cut in from any of them (pressing R straight after a shot).
		var busy = new List<GraphBuilder.StateMachineBuilder.State>();
		if ( First( weapon.SelectAnim, "Select" ) is { } select ) Action( machine.AddState( Play( select ) ), deploy );
		var reloadState = First( weapon.ReloadAnim, "Reload" ) is { } reloadName ? Action( machine.AddState( Play( reloadName, restart: reload ) ), reload ).Hip : null;
		// Fire-on-release weapons (the Husk gun) play KF's Charge, then loop ChargeLoop while the trigger is held
		// (Charge_Iron / ChargeLoop_Iron through the sights); letting go fires from there, like the idle.
		var chargeStates = new List<(GraphBuilder.StateMachineBuilder.State State, bool Aimed)>();
		if ( weapon.Primary is { MaxChargeTime: > 0 } )
		{
			bool aimedCharge = aimIdle is not null && Has( "Charge_Iron" );
			AddCharge( First( "Charge" ), First( "ChargeLoop" ), hip.ToList(), aimedCharge ? builder.And( charging, builder.Not( aiming ) ) : charging, false );
			if ( aimedCharge ) AddCharge( "Charge_Iron", First( "ChargeLoop_Iron" ), aimed.ToList(), charging, true );
		}
		AddFire( weapon.Primary, attack );
		AddFire( weapon.Secondary, attack2 );
		// Let go without firing (out of ammo, put away): back to the stance the player is in.
		foreach ( var (state, wasAimed) in chargeStates )
			machine.AddTransition( state, wasAimed ? aimIdle : idle, builder.Not( charging ), fade );
		if ( reloadState is not null )
			foreach ( var from in busy.Where( s => s != reloadState ) ) machine.AddTransition( from, reloadState, reload, new GraphBuilder.TransitionSettings { Duration = 0.05f } );
		// One-shell-at-a-time weapons (bHoldToReload: the shotguns, the hunting shotgun) have one long clip that loads
		// the whole tube. KF plays it once and cuts it off with the idle when the last needed shell is in
		// (ActuallyFinishReloading), so a top-up of one shell plays one insert. The engine pulses b_reload_finish then,
		// and when the reload is cancelled by firing.
		if ( reloadState is not null && weapon.IncrementalReload )
		{
			if ( aimIdle is not null ) machine.AddTransition( reloadState, aimIdle, builder.And( reloadFinish, aiming ), fade );
			machine.AddTransition( reloadState, idle, reloadFinish, fade );
		}
		return builder.Create( machine.Build(), Path );

		void AddFire( FireInfo fire, GraphBuilder.Node trigger )
		{
			if ( fire is null ) return;
			// Melee weapons pick one of several swings; dual pistols alternate hands (FireRight/FireLeft).
			var variants = new List<string>();
			if ( Has( fire.Anim ) ) variants.Add( fire.Anim );
			foreach ( var alternate in fire.AlternateAnims ) if ( Has( alternate ) && !variants.Contains( alternate, System.StringComparer.OrdinalIgnoreCase ) ) variants.Add( alternate );
			if ( variants.Count == 0 && trigger == attack && Has( "Fire" ) ) variants.Add( "Fire" );
			if ( variants.Count == 0 ) return;
			// Held fire (chainsaw, flamethrower) and KF's high-rate automatics loop a clip while b_firing is set
			// (FireLoopAnim, and FireLoopAimedAnim through the sights) instead of playing one per shot.
			if ( trigger == attack && (fire.Continuous || Has( fire.LoopAnim )) )
			{
				var loop = machine.AddState( Play( First( fire.LoopAnim, variants[0] ), loop: true ) );
				busy.Add( loop );
				var aimedLoopName = aimIdle is not null ? First( fire.LoopAimedAnim ) : null;
				if ( aimedLoopName is not null )
				{
					var aimedLoop = machine.AddState( Play( aimedLoopName, loop: true ) );
					busy.Add( aimedLoop );
					foreach ( var from in aimed ) machine.AddTransition( from, aimedLoop, firing, fade );
					machine.AddTransition( aimedLoop, aimIdle, builder.Not( firing ), fade );
					foreach ( var from in hip ) machine.AddTransition( from, loop, builder.And( firing, builder.Not( aiming ) ), fade );
				}
				else foreach ( var from in hip.Concat( aimed ) ) machine.AddTransition( from, loop, firing, fade );
				machine.AddTransition( loop, idle, builder.Not( firing ), fade );
				return;
			}
			string AimedClip( string name ) => name is not null && Has( name ) && aimIdle is not null ? name : null;

			// Dual pistols: KF strictly alternates hands, so each hand gets its own states, picked by fire_left.
			if ( trigger == attack && Has( fire.AnimLeft ) )
			{
				var rightShot = builder.And( trigger, builder.Not( left ) );
				var leftShot = builder.And( trigger, left );
				var right = Action( machine.AddState( Play( variants[0], restart: trigger ) ), rightShot, AimedClip( fire.AimedAnim ) );
				var leftHand = Action( machine.AddState( Play( fire.AnimLeft, restart: trigger ) ), leftShot, AimedClip( fire.AimedAnimLeft ) );
				// Shots come faster than the clips end, so each hand's shot can start straight from the other's.
				var quick = new GraphBuilder.TransitionSettings { Duration = 0.05f };
				machine.AddTransition( right.Hip, leftHand.Hip, leftShot, quick );
				machine.AddTransition( leftHand.Hip, right.Hip, rightShot, quick );
				if ( right.Aimed is not null && leftHand.Aimed is not null )
				{
					machine.AddTransition( right.Aimed, leftHand.Aimed, leftShot, quick );
					machine.AddTransition( leftHand.Aimed, right.Aimed, rightShot, quick );
				}
				return;
			}
			// Melee weapons pick one of several swings at random.
			var pose = variants.Count == 1 ? Play( variants[0], restart: trigger )
				: builder.ClipVariation( builder.RandomFloat( 0, variants.Count ), variants.Select( v => (Play( v, restart: trigger ), 1) ).ToArray() );
			Action( machine.AddState( pose ), trigger, AimedClip( fire.AimedAnim ) );
		}

		void AddCharge( string start, string loop, List<GraphBuilder.StateMachineBuilder.State> from, GraphBuilder.Node condition, bool isAimed )
		{
			if ( start is null ) return;
			var startState = machine.AddState( Play( start ) );
			foreach ( var state in from ) machine.AddTransition( state, startState, condition, fade );
			chargeStates.Add( (startState, isAimed) );
			// The shot can leave from either state, as it can from the idle.
			(isAimed ? aimed : hip).Add( startState );
			if ( loop is null ) return;
			var loopState = machine.AddState( Play( loop, loop: true ) );
			machine.AddTransition( startState, loopState, machine.Completed( startState ), fade );
			chargeStates.Add( (loopState, isAimed) );
			(isAimed ? aimed : hip).Add( loopState );
		}

		(GraphBuilder.StateMachineBuilder.State Hip, GraphBuilder.StateMachineBuilder.State Aimed) Action( GraphBuilder.StateMachineBuilder.State state, GraphBuilder.Node trigger, string aimedClip = null )
		{
			var quick = new GraphBuilder.TransitionSettings { Duration = 0.05f };
			GraphBuilder.StateMachineBuilder.State aimedState = null;
			if ( aimedClip is not null )
			{
				aimedState = machine.AddState( Play( aimedClip, restart: trigger ) );
				foreach ( var from in aimed ) machine.AddTransition( from, aimedState, trigger, quick );
				machine.AddTransition( aimedState, aimIdle, machine.Completed( aimedState ), fade );
				// At the hip (or while the sights come down) the shot plays the hip clip.
				foreach ( var from in hip ) machine.AddTransition( from, state, builder.And( trigger, builder.Not( aiming ) ), quick );
			}
			else
			{
				foreach ( var from in hip ) machine.AddTransition( from, state, trigger, quick );
				foreach ( var from in aimed ) machine.AddTransition( from, state, trigger, quick );
			}
			// After an action, return to the stance the player is in now (transitions added first are checked first).
			if ( aimIdle is not null ) machine.AddTransition( state, aimIdle, builder.And( machine.Completed( state ), aiming ), fade );
			machine.AddTransition( state, idle, machine.Completed( state ), fade );
			busy.Add( state );
			if ( aimedState is not null ) busy.Add( aimedState );
			return (state, aimedState);
		}
	}
}
