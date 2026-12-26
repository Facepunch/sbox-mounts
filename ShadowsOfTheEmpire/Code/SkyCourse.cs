using Sandbox;
using System;

namespace ShadowsOfTheEmpire;

internal sealed partial class LevelData
{
	internal (Vector3 Position, Rotation Orientation, float Speed) SkyStart( int number )
	{
		var ship = ReadGroups().Find( x => x.Type == 0x53746674 );
		int p = objectOrigin + ship.Offset;
		Require( ship.Count == 1 && ship.Stride == 596 && Big( p+168 ) == (number == 29 ? 1 : 0) );
		return (Position( p+76, true ) * PcMeshes.Scale, Rotation.LookAt( Position( p+44, true ), Position( p+60, true ) ),
			BitConverter.Int32BitsToSingle( Big( p+152 ) ));
	}

	internal SkyCourse ReadSkyCourse()
	{
		var driver = ReadGroups().Find( x => x.Type == 0x43686f72 );
		int p = objectOrigin + driver.Offset;
		Require( driver.Count == 1 && driver.Stride == 372 && Big( p+108 ) == 1 && Big( p+344 ) == 0x1000004 );
		int start = objectOrigin + Big( objectOrigin+20 ) - 4;
		var positions = new Vector3[80];
		var axes = new Vector3[80];
		for ( int i = 0; i < 80; ++i )
		{
			int at = start + 84*i;
			Require( Big( at ) == 1 && Big( at+4 ) == 1 && Big( at+8 ) == (i+1)%80 && Big( at+32 ) == (i+79)%80 );
			positions[i] = Position( at+56, true );
			axes[i] = Position( at+68, true );
		}
		float F( int offset ) => BitConverter.Int32BitsToSingle( Big( p+offset ) );
		return new SkyCourse( positions, axes, F(92), F(96), F(100) );
	}
}

// 44F610 multiplies [t³,t²,t,1] by 6F0DD0 for both XYZ and the
// orientation vector. 6F0E10 supplies the derivative before normalization.
internal sealed class SkyCourse( Vector3[] points, Vector3[] axes, float speed, float start, float scale )
{
	internal readonly float Speed = speed, Start = start, InitialScale = scale;
	static Vector3 Curve( Vector3[] data, int node, float t, bool derivative )
	{
		float u = t*t;
		float v = (float)((double)t*t*t);
		float a, b, c, d;
		if ( derivative )
		{
			a = -.5f*u+t-.5f;
			b = 1.5f*u-2*t;
			c = -1.5f*u+t+.5f;
			d = .5f*u;
		}
		else
		{
			a = -v/6+.5f*u-.5f*t+1f/6;
			b = .5f*v-u+2f/3;
			c = -.5f*v+.5f*u+.5f*t+1f/6;
			d = v/6;
		}
		return data[(node+79)%80]*a + data[node]*b + data[(node+1)%80]*c + data[(node+2)%80]*d;
	}

	internal float Scale( int node, float fraction ) => Curve( points, node, fraction, true ).Length;

	internal (Vector3 Position, Rotation Orientation) Sample( int node, float fraction )
	{
		var tangent = Curve( points, node, fraction, true );
		if ( tangent.LengthSquared < .00000001f ) tangent = Curve( points, node, fraction < .5f ? .001f : .999f, true );
		return (Curve( points, node, fraction, false ) * PcMeshes.Scale,
			Rotation.LookAt( tangent, Curve( axes, node, fraction, false ) ));
	}
}

internal struct SkyCursor
{
	internal int Node;
	internal float Fraction, Distance;
	internal void Begin( SkyCourse course )
	{
		Node = 1;
		Fraction = course.Start;
		Distance = course.InitialScale;
	}
	internal void Move( SkyCourse course, float speed, double dt )
	{
		float delta = (float)(speed*dt);
		Fraction += Distance >= .0001f ? (float)(200.0*delta/Distance) : Math.Sign( speed );
		if ( Fraction > 1 ) { Fraction -= 1; Node = (Node+1)%80; }
		else if ( Fraction < 0 ) { Fraction += 1; Node = (Node+79)%80; }
		Distance = course.Scale( Node, Fraction );
	}
}
