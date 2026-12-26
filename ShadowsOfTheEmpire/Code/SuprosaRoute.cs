using Sandbox;
using System;
using System.Linq;

namespace ShadowsOfTheEmpire;

internal sealed partial class LevelData
{
	// Immutable section data. No stream, decoded bank or scene is retained.
	internal sealed record SuprosaExit( int Region, Vector3 Arrival, SewerData Controllers );

	internal SuprosaExit ReadSuprosaExit( int section, Region[] regions )
	{
		Require( section is 20 or 21 or 22 );
		var specs = Controls( regions, true );
		Require( specs.Length == (section == 20 ? 28 : section == 21 ? 42 : 57) && specs.All( c => c != null ) );
		var bank = ScriptBank( regions, specs, section );
		Require( bank.ShotIndex == -1 );
		if ( section == 22 ) return new( -1, default, bank );
		var entrance = specs.Single( c => c.Transfer && c.Enter );
		var region = regions[entrance.RegionId];
		float Coordinate( int tag ) => BitConverter.Int32BitsToSingle( region.Value( tag ) );
		var arrival = new Vector3( Coordinate( 29 ), Coordinate( 30 ), Coordinate( 31 ) );
		// Only Humn0 receives TelP. DATA20 dispatches from another region's
		// lift, so the emitting controller cannot identify the occupied floor.
		var send = specs.SelectMany( c => c.Actions ).Single( a => a.Opcode == 0x54656c50 );
		Require( send.Binding == new ObjectId( 0x48756d6e, 0 ) );
		var mover = specs[send.Owner];
		Require( mover.Kind == 4 && mover.RegionId == (section == 20 ? 1 : 17) );
		return new( region.Id, arrival, bank );
	}
}

// One sequence per host section. The transition latch belongs to the Humn
// receiver. Keep this separate from map selection and player movement.
internal sealed class SuprosaRoute
{
	readonly LevelData.SuprosaExit exit;
	internal readonly SewerSequence Sequence;
	internal Action<LevelData.ScriptAction> Effect;
	bool pending;

	internal SuprosaRoute( LevelData.SuprosaExit data )
	{
		exit = data;
		Sequence = new SewerSequence( data.Controllers, Receive );
	}

	void Receive( LevelData.ScriptAction action )
	{
		if ( action.Opcode == 0x54656c50 && action.Binding.Type == 0x48756d6e && action.Binding.Index == 0 )
			pending = true;
		else Effect?.Invoke( action );
	}

	// Caller supplies the occupied-region change (49EDE9), not every stay.
	internal void Enter( int region, float dt )
	{
		if ( region >= 0 ) Sequence.Enter( region, dt );
	}

	internal void Step( float dt ) => Sequence.Step( dt );

	// 449448..449866 consumes the latch even on departure or inhibition.
	// Returned coordinates are in PC units. 4497B8 requests mode 7 for 2s.
	internal readonly record struct Transfer( Vector3 Arrival, float Seconds );
	internal Transfer? Consume( int occupiedRegion, bool inhibited )
	{
		if ( !pending ) return null;
		pending = false;
		return !inhibited && occupiedRegion == exit.Region ? new Transfer( exit.Arrival, 2 ) : null;
	}
}
