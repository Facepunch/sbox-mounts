using EvolutionEngine.Formats;

namespace EvolutionEngine;

/// <summary>What the engine of a vehicle does.</summary>
public enum JetState
{
	Off,
	Idle,
	Move,
	Reverse,
	Thrust
}

/// <summary>The sounds of an engine, which the game lists for everything that flies.</summary>
internal sealed class JetSounds
{
	readonly SequencePlayer _always, _idle, _move, _reverse, _thrust, _moveTurn, _thrustTurn;
	readonly WarframeSound _moveStart, _moveStop, _thrustStart;
	JetState _state;

	/// <param name="path">The entry of the jet pack in Packages.bin.</param>
	/// <param name="always">A sequence for as long as somebody drives, or null.</param>
	public JetSounds( SoundLibrary library, SoundSource source, string path, string always = null )
	{
		_always = Player( always );
		_idle = Player( library.Value( path, "IdleSequencerType" ) );
		_move = Player( library.Value( path, "MoveSequencerType" ) );
		_reverse = Player( library.Value( path, "MoveBackwardSequencerType" ) );
		_thrust = Player( library.Value( path, "ThrustSequencerType" ) );
		_moveTurn = Player( library.Value( path, "MoveBankSequencerType" ) );
		_thrustTurn = Player( library.Value( path, "ThrustBankSequencerType" ) );
		_moveStart = library.Find( library.Value( path, "MoveStartTrigger" ) );
		_moveStop = library.Find( library.Value( path, "MoveStopTrigger" ) );
		_thrustStart = library.Find( library.Value( path, "ThrustStartTrigger" ) );

		SequencePlayer Player( string sequence ) => new( library, source, library.Sequence( sequence ) );
	}

	/// <returns>A sound for the change of state, or null.</returns>
	public WarframeSound Update( JetState state, bool own, float speed, bool turning )
	{
		_always.Update( state != JetState.Off, own, speed );
		_idle.Update( state == JetState.Idle, own, speed );
		_move.Update( state == JetState.Move, own, speed );
		_reverse.Update( state == JetState.Reverse, own, speed );
		_thrust.Update( state == JetState.Thrust, own, speed );
		_moveTurn.Update( state == JetState.Move && turning, own, speed );
		_thrustTurn.Update( state == JetState.Thrust && turning, own, speed );

		var before = _state;
		_state = state;
		if ( before == state ) return null;
		if ( state == JetState.Thrust ) return _thrustStart;
		bool moved = before > JetState.Idle, moves = state > JetState.Idle;
		// Getting off has a sound of its own.
		return moves && !moved ? _moveStart : moved && state == JetState.Idle ? _moveStop : null;
	}

	public void Stop()
	{
		foreach ( var player in new[] { _always, _idle, _move, _reverse, _thrust, _moveTurn, _thrustTurn } ) player.Cut();
		_state = JetState.Off;
	}
}
