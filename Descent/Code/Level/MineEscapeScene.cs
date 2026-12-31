using System;

namespace Descent;

public sealed partial class DescentLevel
{
	PyroGX _escapingShip;
	ModelRenderer _exitModel;
	int _chaseWait, _wallWait, _chaseSounds;
	bool _outside, _swapExit;

	void ClearEscape()
	{
		ClearWalk();
		LeaveExterior();
		if ( _escapingShip.IsValid() ) _escapingShip.EndEscape();
		_escapingShip = null;
		_exitModel = null;
		_chaseWait = _wallWait = _chaseSounds = 0;
		_outside = _swapExit = false;
	}

	void AdvanceEscape( MineEscape run )
	{
		const int frame = MineClock.Frame;
		var phase = run.Phase;
		if ( !_outside && phase == EscapePhase.Outside &&
			(run.Pilot.Position - run.Portal).Dot( run.Exit.Forward ) > 0 )
		{
			_outside = _swapExit = true;
			var point = WorldTransform.PointToWorld( run.Portal.Position );
			if ( !run.Walking ) ExitBlast( point );
			DescentEffects.PlayGameSound( 31, point );
			_materials.Flash( 0, 0 );
		}
		else if ( _swapExit )
		{
			// ENDLEVEL.C sets ext_expl_halflife to the full lifetime, so the
			// first positive step after detonation crosses the threshold.
			_swapExit = false;
			if ( !run.Walking && _exitModel.IsValid() ) _exitModel.Model = ExitModel( true );
		}

		if ( !_outside && (_chaseWait -= frame) < 0 )
		{
			var axis = run.Pilot.Orientation;
			var local = run.Pilot.Position - axis.Forward.Scale( (run.Walking ? 20 * 65536 : run.Radius * 5) )
				+ axis.Right.Scale( (Random15() - 16383) * 15 ) + axis.Up.Scale( (Random15() - 16383) * 15 );
			if ( Mine.FindSegment( local, run.Pilot.Segment ) >= 0 )
			{
				var p = WorldTransform.PointToWorld( local.Position );
				DescentEffects.PlayClip( 58, p, 20 * PolyModelLoader.UnitScale );
				if ( Random15() < 10000 || ++_chaseSounds == 7 )
				{
					DescentEffects.PlayGameSound( 31, p );
					_chaseSounds = 0;
				}
			}
			_chaseWait = 0x2000 + Random15() / 4;
		}
		if ( phase is EscapePhase.Tunnel or EscapePhase.LookBack && (_wallWait -= frame) < 0 )
		{
			var axis = run.Pilot.Orientation;
			var target = run.Pilot.Position + axis.Right.Scale( (Random15() - 16383) * 100 )
				+ axis.Up.Scale( (Random15() - 16383) * 100 ) + axis.Forward.Scale( Random15() * (phase == EscapePhase.Tunnel ? 200 : 60) );
			Span<int> path = stackalloc int[100];
			var hit = Mine.Sweep( Walls, run.Pilot.Segment, run.Pilot.Position, target, 0, path );
			if ( hit.Blocked && hit.Segment >= 0 )
				DescentEffects.PlayClip( 2, WorldTransform.PointToWorld( hit.Position.Position ), (3 + Random15() * 6 / 65536f) * PolyModelLoader.UnitScale );
			_wallWait = (0xa00 + Random15() / 8) / 2;
		}
		run.Tick( Mine );
		if ( phase != run.Phase && run.Phase == EscapePhase.Outside )
			ShowExterior( run, run.Walking ? null : _escapingShip?.GameObject, false );
		if ( run.Walking )
		{
			if ( _escapingShip.IsValid() ) WalkerPose( _escapingShip, run );
			return;
		}
		if ( _escapingShip.IsValid() && TryGetExitView( out var pose, out _ ) )
			_escapingShip.FlyEscape( pose );
	}

	Model ExitModel( bool destroyed ) => Model.Load( $"mount://descent/models/model_{_pig.ExitModel( destroyed ):00}.vmdl" );
}

public sealed partial class PyroGX
{
	DescentLevel _escapeLevel;
	bool ExternalView => _escapeLevel.IsValid() && _escapeLevel.ExitPhase is EscapePhase.LookBack or EscapePhase.Outside or EscapePhase.Stopped or EscapePhase.Finished;

	internal void BeginEscape( DescentLevel level )
	{
		_escapeLevel = level;
		_velocity = _spin = _move = _turn = default;
		_pendingLook = default;
		_fire = _fireHeld = _charging = _missile = false;
		Charge = 0;
	}
	internal void FlyEscape( Transform pose )
	{
		WorldPosition = pose.Position;
		WorldRotation = pose.Rotation;
	}
	internal void EndEscape()
	{
		_escapeLevel = null;
	}
}
