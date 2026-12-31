using Sandbox;
using System;
using System.IO;

namespace ShadowsOfTheEmpire;

internal sealed partial class LevelData
{
	internal Basis TrainPlacement( Region sector )
	{
		int p = TrainRoot( sector ).Node;
		return new( Position( p + 20 ) * 10, Position( p + 32 ) * 10, Position( p + 44 ) * 10, sector.Point * 10 );
	}

	internal TrainRoute ReadRoute( Stream exe )
	{
		Require( Big( objectOrigin ) == 4 );
		int start = objectOrigin + Big( objectOrigin + 20 ) - 4;
		var nodes = new TrainRoute.Node[143];
		for ( int i = 0; i < nodes.Length; ++i )
		{
			int p = start + 84 * i;
			int Link( int count, int value )
			{
				Require( count is >= 0 and <= 2 );
				if ( count == 0 ) return -1;
				Require( value >= 0 && value < nodes.Length );
				return value;
			}
			nodes[i] = new( Position( p + 56, true ), Position( p + 68, true ),
				Link( Big( p ), Big( p + 8 ) ), Link( Big( p + 4 ), Big( p + 32 ) ),
				Link( Big( p + 4 ) == 2 ? 1 : 0, Big( p + 36 ) ) );
		}
		var group = ReadGroups().Find( g => g.Type == 0x54726169 );
		Require( group.Count == 23 && group.Stride == 420 );
		var cars = new TrainRoute.Car[group.Count];
		for ( int i = 0; i < cars.Length; ++i )
		{
			int p = objectOrigin + group.Offset + i * group.Stride;
			var root = Big( p + 132 );
			int model = -1;
			if ( root != 0 )
			{
				int node = ReadRoot( root, Position( p + 76, true ) ).Node;
				int child = Pointer( Pointer( node + 16 ) );
				int mesh = Pointer( Pointer( child + 16 ) );
				model = (Big( p + 136 ) & 0xffffff);
				Require( NodeInfo( node ).Count == 1 && NodeInfo( child ) == (24,1) &&
					Position( child + 20 ) == Vector3.Forward * .1f && Position( child + 32 ) == Vector3.Left * .1f &&
					Position( child + 44 ) == Vector3.Up * .1f && Position( child + 56 ) == Vector3.Zero &&
					mesh == Pointer( header + 36 ) + model * 24 && Big( p + 136 ) >> 24 == 5 );
			}
			var size = Position( p + 356, true );
			cars[i] = new( model, size.y + size.z );
		}
		return new TrainRoute( nodes, cars, exe );
	}

	internal System.Collections.Generic.HashSet<int> TrainGeometry( int table, int id )
	{
		Require( table is 28 or 36 );
		int node = Pointer( header + table ) + id * (table == 28 ? 20 : 24);
		Require( NodeInfo( node ).Table == table );
		return ModelGeometry( new( node, default, default ) );
	}
}

// DATA08 rail graph and the RSet records from Shadows.exe. Scene lifetime only.
internal sealed class TrainRoute
{
	internal readonly record struct Node( Vector3 P, Vector3 Up, int Next, int Previous, int Alternate );
	internal readonly record struct Car( int Model, float Reach );
	internal struct State
	{
		internal int A, B, C, D, Branch, Behind, Ahead, Pull, End;
		internal float Speed, T, Length, Target;
		internal bool Seeking;
		internal Vector3 Position, Forward, Up;
	}
	readonly Node[] nodes;
	internal readonly Car[] Cars;
	readonly State[][] reset;
	internal sealed record Definition( Node[] Track, Car[] Models, State[][] Formations );
	internal Definition Source => new( nodes, Cars, reset );

	internal TrainRoute( Definition data )
	{
		nodes = data.Track;
		Cars = data.Models;
		reset = data.Formations;
		Restore( 0 );
	}
	internal readonly State[] Live = new State[23];
	internal int Checkpoint { get; private set; }
	internal int Rider => Checkpoint switch { 0 or 1 => 0, 2 or 4 or 5 => 1, 3 => 3, 6 => 5, 7 => 9, _ => 13 };

	internal TrainRoute( Node[] track, Car[] cars, Stream exe )
	{
		reset = new State[9][];
		nodes = track;
		Cars = cars;
		int[] offsets = [0xb80b8,0xb8598,0xb9e30,0xb8a78,0xba310,0xba7f0,0xb8f58,0xb9438,0xb9918];
		using var r = new BinaryReader( exe, System.Text.Encoding.UTF8, true );
		int Index( int min, int max )
		{
			int i = r.ReadInt32();
			if ( i < min || i >= max ) throw new InvalidDataException( "Invalid train index" );
			return i;
		}
		for ( int k = 0; k < reset.Length; ++k )
		{
			exe.Position = offsets[k];
			var states = reset[k] = new State[23];
			// Last table writes car zero twice, in order.
			for ( int j = k == 8 ? -1 : 0; j < states.Length; ++j )
			{
				int i = Index( 0, 23 );
				if ( i != Math.Max( 0, j ) ) throw new InvalidDataException( "Unexpected train order" );
				var state = new State {
					A = Index( 0, 143 ), B = Index( 0, 143 ), C = Index( 0, 143 ), D = Index( 0, 143 ),
					Speed = r.ReadSingle(), T = r.ReadSingle(), Length = r.ReadSingle(), Branch = Index( 0, 2 ),
					Target = r.ReadSingle(), Behind = Index( -1, 23 ), Ahead = Index( -1, 23 ),
					Seeking = r.ReadInt16() == 1, Pull = r.ReadInt16()
				};
				if ( !(state.Speed is >= -1 and <= 1 && state.T is >= 0 and <= 1 &&
					state.Target is >= -1 and <= 1 && state.Length > 0 && float.IsFinite( state.Length ) &&
					state.Pull is >= -1 and <= 1) )
					throw new InvalidDataException( "Invalid train formation" );
				states[i] = state;
			}
			if ( r.ReadInt32() != -1 ) throw new InvalidDataException( "Missing train terminator" );
		}
		Restore( 0 );
	}

	internal void Restore( int checkpoint )
	{
		Checkpoint = checkpoint;
		finalRelease = false;
		Ending = false;
		Array.Copy( reset[checkpoint], Live, Live.Length );
		for ( int i = 0; i < Live.Length; ++i ) Pose( ref Live[i] );
		Step( .05f, false );
		Step( .05f, false );
	}

	void Pose( ref State s, float lift = .18f )
	{
		var a = nodes[s.A]; var b = nodes[s.B]; var c = nodes[s.C]; var d = nodes[s.D];
		float t = s.T, v = 1 - t;
		float x = v*v*v / 6, y = (4-6*t*t+3*t*t*t)/6, z = (4-6*v*v+3*v*v*v)/6, w = t*t*t/6;
		s.Position = a.P*x + b.P*y + c.P*z + d.P*w + Vector3.Up * lift;
		Vector3 up = a.Up*x + b.Up*y + c.Up*z + d.Up*w;
		var tangent = ((b.P-a.P)*(v*v) + (c.P-b.P)*(1+2*t*v) + (d.P-c.P)*(t*t)) * .5f;
		s.Length = tangent.Length;
		s.Forward = tangent.Normal;
		s.Up = Vector3.Cross( Vector3.Cross( s.Forward, up ), s.Forward ).Normal;
	}

	internal void Advance( ref State s, float dt, float lift )
	{
		if ( s.Speed != 0 && s.End != Math.Sign( s.Speed ) )
			s.T += s.Length < .0001f ? Math.Sign( s.Speed ) : dt * 200 * s.Speed / s.Length;
		if ( !float.IsFinite( s.T ) || Math.Abs( s.T ) > nodes.Length )
			throw new InvalidDataException( "Invalid train traversal" );
		while ( s.T > 1 )
		{
			int n = nodes[s.D].Next;
			if ( n < 0 ) { s.End = 1; s.T = 1; break; }
			(s.A,s.B,s.C,s.D) = (s.B,s.C,s.D,n);
			s.End = 0;
			s.T--;
		}
		while ( s.T < 0 )
		{
			var node = nodes[s.A];
			int n = s.Branch == 1 && node.Alternate >= 0 ? node.Alternate : node.Previous;
			if ( n < 0 ) { s.End = -1; s.T = 0; break; }
			(s.A,s.B,s.C,s.D) = (n,s.A,s.B,s.C);
			s.End = 0;
			s.T++;
		}
		Pose( ref s, lift );
	}

	internal void Step( float dt, bool seek = true )
	{
		for ( int i = 0; i < Live.Length; ++i )
		{
			ref var s = ref Live[i];
			if ( seek && s.Seeking )
			{
				float diff = s.Target - s.Speed;
				s.Seeking = MathF.Abs( diff ) > .002f;
				s.Speed = s.Seeking ? s.Speed + diff * .008f : s.Target;
			}
			bool ended = s.End == 1;
			Advance( ref s, dt, .18f );
			if ( ended && i is 2 or 3 )
			{
				s.Speed = -.01f; s.Target = -.05f; s.Seeking = true; s.Pull = s.End = 0;
			}
			int j = s.Pull == 1 ? s.Ahead : s.Pull == -1 ? s.Behind : -1;
			if ( j < 0 ) continue;
			ref var other = ref Live[j];
			var gap = other.Position - s.Position - (s.Forward * Cars[i].Reach + other.Forward * Cars[j].Reach) * s.Pull;
			s.Speed = other.Speed + Vector3.Dot( gap, s.Pull == 1 ? s.Forward : other.Forward ) / 300;
		}
	}

	bool finalRelease;
	internal bool Ending { get; private set; }
	internal bool Finished => Ending && Live[17].Position.x > 540;

	internal void Land( int car )
	{
		if ( finalRelease || car is not (16 or 22) ) return;
		finalRelease = true;
		Release( 13, 16, .06f );
	}

	void Seek( int i, float target )
	{
		Live[i].Target = target;
		Live[i].Seeking = true;
	}
	void Release( int from, int to, float speed )
	{
		Live[to].Pull = 0;
		for ( int i = from; i < to; ++i ) Seek( i, 0 );
		Seek( to, speed );
	}
	internal void Enter( int sector )
	{
		switch ( sector )
		{
			case 6: Live[1].Pull = -1; Checkpoint = 1; break;
			case 9: Release( 0, 1, .06f ); break;
			case 11: Live[2].Pull = -1; break;
			case 12: Checkpoint = 2; break;
			case 14: Live[4].Pull = -1; Checkpoint = 3; break;
			case 17: Live[18].Pull = 1; break;
			case 18: Live[19].Pull = -1; break;
			case 19: Live[19].Behind = 18; Live[18].Ahead = 4; Checkpoint = 4; break;
			case 20: Seek( 18, 0 ); Live[18].Pull = 0; Live[19].Behind = 1; Live[20].Pull = -1; break;
			case 21: Live[19].Pull = 1; Live[20].Behind = 1; Live[21].Pull = -1; break;
			case 23: Checkpoint = 5; break;
			case 26: Live[6].Pull = -1; break;
			case 28: Checkpoint = 6; break;
			case 29: Release( 1, 6, .06f ); break;
			case 34: Release( 6, 7, .06f ); break;
			case 35: Release( 7, 8, .06f ); break;
			case 36: Release( 8, 9, .06f ); Live[10].Pull = -1; break;
			case 37: Checkpoint = 7; break;
			case 38: Release( 9, 10, .05f ); break;
			case 39: Release( 10, 11, .04f ); break;
			case 42: Release( 11, 12, .05f ); break;
			case 43: Release( 12, 13, .06f ); Live[14].Pull = -1; Checkpoint = 8; break;
			case 44: Live[16].Pull = -1; break;
			case 48: Seek( 13, 0 ); Seek( 14, 0 ); Seek( 15, 0 ); break;
			case 50: Seek( 16, .07f ); break;
			case 51: Ending = true; Seek( 16, .09f ); break;
		}
	}
}
