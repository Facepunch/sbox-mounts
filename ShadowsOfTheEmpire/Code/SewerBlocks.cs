using Sandbox;
using System;

namespace ShadowsOfTheEmpire;

internal sealed partial class LevelData
{
	void BindBlock( int p, int dfob, GameObject obj, float units )
	{
		float F( int k ) => BitConverter.Int32BitsToSingle( Big( p + k ) );
		// These three DATA25 blocks snap outward and stop permanently.
		// Reject other Blok variants instead of treating their rates as zero.
		Require( Big( p + 96 ) == 0 && Big( p + 100 ) == 0x6001 && F( 104 ) == 100 &&
			F( 196 ) == 0 && F( 204 ) == 0 && F( 212 ) == -1 && F( 192 ) == 20 &&
			Position( p + 180, true ) == Position( p + 76, true ) );
		var block = obj.AddComponent<SewerBlock>();
		block.Dfob = dfob;
		block.InitialWait = F( 216 );
		block.Rest = obj.LocalPosition;
		block.Destination = (Position( p + 180, true ) + Position( p + 44, true ) * F( 192 )) * units;
		// 4259F0 uses the inverse transform followed by independent local
		// min/max clamps. Keep the collider on the same matrix as the model.
		var lo = Position( p + 252, true );
		var hi = Position( p + 240, true );
		var box = obj.AddComponent<BoxCollider>();
		box.Center = (hi + lo) * (.5f * units);
		box.Scale = (hi - lo) * units;
		obj.Tags.Add( "world" );
	}
}

internal sealed class SewerBlockState( float wait )
{
	internal int Flags { get; private set; } = 0x6001;
	internal bool Open { get; private set; }
	float timer = wait;

	internal void Signal( int opcode )
	{
		if ( opcode == 0x4d737431 ) Flags &= ~0xe000; // Mst1 at 425877
	}

	internal void Advance( float dt, float distanceSquared, bool linked )
	{
		// 4254E0. A near player can clear the range lock alone.
		if ( (Flags & 0x4000) != 0 && (timer -= dt) < 0 )
		{
			if ( distanceSquared > 100 * 100 ) timer = 2;
			else { timer = 0; Flags &= ~0x4000; }
		}
		// 425570 checks 42AF20, the high visibility byte set through
		// tag 7 -> tag 23 at 49F162. Wait -1 relocks on arrival.
		if ( Open || (Flags & 0xe000) != 0 || !linked ) return;
		Open = true;
		Flags |= 0x2000;
	}
}

public sealed class SewerBlock : Component
{
	[Property] public int Dfob { get; set; }
	[Property] public float InitialWait { get; set; }
	[Property] public Vector3 Rest { get; set; }
	[Property] public Vector3 Destination { get; set; }
	internal EchoEncounter Combat;
	bool Open { get; set; }
	bool Visible { get; set; }
	SewerBlockState state;
	ModelRenderer renderer;

	protected override void OnStart()
	{
		state ??= new( InitialWait );
		renderer = GameObject.GetComponent<ModelRenderer>( true );
	}

	internal void Signal( int opcode ) => (state ??= new( InitialWait )).Signal( opcode );

	internal void Advance( Vector3 player, float dt, bool linked )
	{
		state ??= new( InitialWait );
		Visible = linked;
		if ( state.Open ) return;
		state.Advance( dt, ((player - WorldPosition) / PcMeshes.Scale).LengthSquared, linked );
		if ( !state.Open ) return;
		Open = true;
		LocalPosition = Destination;
	}

	protected override void OnUpdate()
	{
		if ( Combat.IsValid() && Combat.Motion.IsValid() )
		{
			if ( Networking.IsHost ) Combat.Motion.Record( Dfob, new Vector4( Open ? 1 : 0, Visible ? 1 : 0, 0, 0 ) );
			else if ( Combat.Motion.Read( Dfob, out var sample ) )
			{
				LocalPosition = sample.x != 0 ? Destination : Rest;
				Visible = sample.y != 0;
			}
		}
		if ( renderer.IsValid() && renderer.Enabled != Visible ) renderer.Enabled = Visible;
	}
}
