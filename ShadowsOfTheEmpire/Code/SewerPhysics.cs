using Sandbox;
using System;
using System.Linq;
using System.Buffers.Binary;
using System.Collections.Generic;

namespace ShadowsOfTheEmpire;

internal sealed partial class LevelData
{
	internal sealed record SewerContact( int Region, int Index, bool Carrier, SewerTriangle[] Triangles );
	internal sealed record SewerContacts( SewerContact[] Surfaces, int[][] Rotors );

	// 49F4E0 enumerates the collision neighborhood at runtime +BC,
	// not the longer tag 7 render and Use list. Keep the original order.
	SewerContacts ReadContacts( Region[] regions, Control[] controls )
	{
		var surfaces = new List<SewerContact>( 7 );
		var neighbors = new int[regions.Length][];
		var rotor = new int[regions.Length];
		Array.Fill( rotor, -1 );
		int carrierCount = 0;
		foreach ( var r in regions )
		{
			var links = new List<int>();
			for ( int p = r.Address + 184; Big( p ) != 0; p += 4 )
			{
				int address = Payload( Big( p ), 52 );
				int id = Big( address - 4 );
				Require( (uint)id < regions.Length && regions[id].Address == address && links.Count < regions.Length );
				links.Add( id );
			}
			neighbors[r.Id] = links.ToArray();
			int flags = Big( r.Address + 12 );
			bool carry = (flags & 0x200) != 0;
			if ( !carry && (flags & 0x40002) != 0x40002 ) continue;
			int index = Array.FindIndex( controls, c => c.RegionId == r.Id );
			Require( index >= 0 && r.Tags.Contains( 16 ) && r.Tags.Contains( 17 ) );
			List<Part> parts;
			if ( carry )
			{
				Require( r.Value( 25 ) == r.Value( 16 ) && controls[index].Kind == 3 );
				parts = MovingParts( r, out _, 15 );
				carrierCount++;
			}
			else
			{
				Require( !r.Tags.Contains( 20 ) && controls[index].Kind == 0 && (flags & 4) != 0 );
				int group = r.Value( 13 );
				Require( group >> 24 == 3 );
				parts = DetailParts( Pointer( header + 28 ) + 20 * (group & 0xffffff) );
				rotor[r.Id] = surfaces.Count;
			}
			var triangles = new List<SewerTriangle>();
			foreach ( var part in parts ) ContactTriangles( part, triangles );
			Require( triangles.Count > 0 );
			surfaces.Add( new( r.Id, index, carry, triangles.ToArray() ) );
		}
		Require( carrierCount == 2 && surfaces.Count == 7 );
		var visits = new int[regions.Length][];
		for ( int i = 0; i < visits.Length; ++i )
		{
			var order = new List<int>();
			foreach ( int id in neighbors[i] )
			{
				if ( rotor[id] >= 0 ) order.Add( rotor[id] );
				foreach ( int next in neighbors[id] )
					if ( rotor[next] >= 0 ) order.Add( rotor[next] );
			}
			if ( rotor[i] >= 0 ) order.Add( rotor[i] );
			visits[i] = order.ToArray();
		}
		return new( surfaces.ToArray(), visits );
	}

	// 46B050 consumes packed triangle lists, quads and strips. Quad
	// collision uses the B-D diagonal at 46C200, independent of drawing.
	void ContactTriangles( Part part, List<SewerTriangle> output )
	{
		int r = Record( part.Record );
		int indices = Pointer( r + 32 ), vertices = Pointer( header + 68 );
		int count = Word( r + 24 ) & 0xffff, type = Word( r + 24 ) >> 16;
		Require( type is 3 or 4 or 5 or 7 );
		int lengths = type is 5 or 7 ? Pointer( r + 28 ) : 0;
		Vector3 Vertex( int j ) => part.Matrix.Apply( Position( vertices +
			12 * BinaryPrimitives.ReadUInt16LittleEndian( Slice( indices + 2 * j, 2 ) ) ) );
		for ( int i = 0; i < count; ++i )
		{
			int n = type is 5 or 7 ? Word( lengths + 4 * i ) : type;
			Require( n >= 3 && n <= 65535 );
			if ( type == 4 )
			{
				output.Add( new( Vertex( 0 ), Vertex( 1 ), Vertex( 3 ) ) );
				output.Add( new( Vertex( 1 ), Vertex( 2 ), Vertex( 3 ) ) );
			}
			else for ( int k = 0; k < n - 2; ++k )
			{
				int a = k & 1;
				output.Add( new( Vertex( k + a ), Vertex( k + 1 - a ), Vertex( k + 2 ) ) );
			}
			indices += 2 * n;
		}
	}
}

internal readonly record struct SewerTriangle( Vector3 A, Vector3 B, Vector3 C )
{
	internal bool Floor( Vector3 p, out float z )
	{
		z = 0;
		var u = B - A;
		var v = C - A;
		var d = p - A;
		float det = u.x * v.y - u.y * v.x;
		if ( det == 0 ) return false;
		float s = (d.x * v.y - d.y * v.x) / det;
		float t = (u.x * d.y - u.y * d.x) / det;
		if ( s < 0 || t < 0 || s + t > 1 ) return false;
		z = A.z + s * u.z + t * v.z;
		return true;
	}

	// 46B790 projects onto the face, then checks edge segments when
	// outside. The DATA25 probe has two-sided flag 6F2BA0 set.
	internal Vector3 Closest( Vector3 p )
	{
		var ab = B - A;
		var ac = C - A;
		var n = Vector3.Cross( ab, ac );
		if ( n.LengthSquared > 0 )
		{
			var q = p - n * ((p - A).Dot( n ) / n.LengthSquared);
			if ( Vector3.Cross( ab, q - A ).Dot( n ) >= 0 &&
				Vector3.Cross( C - B, q - B ).Dot( n ) >= 0 &&
				Vector3.Cross( A - C, q - C ).Dot( n ) >= 0 ) return q;
		}
		static Vector3 Edge( Vector3 point, Vector3 x, Vector3 y )
		{
			var d = y - x;
			return d.LengthSquared == 0 ? x : x + d * Math.Clamp( (point - x).Dot( d ) / d.LengthSquared, 0, 1 );
		}
		var a = Edge( p, A, B );
		var b = Edge( p, B, C );
		var c = Edge( p, C, A );
		var nearest = (p - b).LengthSquared < (p - a).LengthSquared ? b : a;
		return (p - c).LengthSquared < (p - nearest).LengthSquared ? c : nearest;
	}
}

internal static class SewerPhysics
{
	internal static bool Carry( float previousHeight, Vector3 point, SewerTriangle[] caps, out float height )
	{
		float high = float.NegativeInfinity;
		foreach ( var cap in caps )
			if ( cap.Floor( point, out var floor ) && floor > high && floor < point.z + 4.5f ) high = floor;
		height = point.z - high;
		return float.IsFinite( height ) && previousHeight > -.5f && previousHeight < 5.5f;
	}

	// 46CAC0. Strict radius squared, closest surface, vertical correction
	// enabled. With the Humn secondary radius zero the result is 0 or 1.
	internal static bool Solve( SewerTriangle[] faces, ref Vector3 p, float radius )
	{
		float best = radius * radius;
		Vector3 offset = default;
		bool contact = false;
		foreach ( var triangle in faces )
		{
			var delta = p - triangle.Closest( p );
			if ( delta.LengthSquared >= best ) continue;
			best = delta.LengthSquared;
			offset = delta;
			contact = true;
		}
		if ( contact && best > 0 )
		{
			float length = MathF.Sqrt( best );
			p += (length < .0001f ? offset : offset.Normal) * (radius - length);
		}
		return contact;
	}

	internal static float Raw( int difficulty, float dt, float roll ) =>
		(float)((.7 + .3 * roll) * (10 + 20 * (difficulty - 1)) * dt);
}
