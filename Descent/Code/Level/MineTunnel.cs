using System;

namespace Descent;

internal sealed partial class RetailMine
{
	// VECMAT.ASM uses pitch, bank, heading in signed 16-bit turns.
	internal readonly record struct Attitude( Point Right, Point Up, Point Forward )
	{
		internal static Attitude Look( Point forward, Point up )
		{
			var f = forward.Unit( forward.Length );
			var r = up.Unit( up.Length ).CrossProduct( f );
			r = r.Unit( r.Length );
			return new( r, f.CrossProduct( r ), f );
		}

		internal Point Angles()
		{
			int heading = Atan( Forward.Z, Forward.X );
			int sh = Sin( heading ), ch = Sin( heading + 16384 );
			int cp = Math.Abs( ch ) > Math.Abs( sh ) ? Div( Forward.Z, ch ) : Div( Forward.X, sh );
			int bank = cp == 0 ? 0 : Atan( Div( Up.Y, cp ), Div( Right.Y, cp ) );
			return new( Atan( cp, -Forward.Y ), bank, heading );
		}

		internal static Attitude Rotate( Point angles )
		{
			int sp = Sin( angles.X ), cp = Sin( angles.X + 16384 );
			int sb = Sin( angles.Y ), cb = Sin( angles.Y + 16384 );
			int sh = Sin( angles.Z ), ch = Sin( angles.Z + 16384 );
			int sbsh = Product( sb, sh ), cbch = Product( cb, ch ), cbsh = Product( cb, sh ), sbch = Product( sb, ch );
			return new( new( cbch + Product( sbsh, sp ), Product( sb, cp ), Product( sbch, sp ) - cbsh ),
				new( Product( cbsh, sp ) - sbch, Product( cb, cp ), sbsh + Product( cbch, sp ) ),
				new( Product( sh, cp ), -sp, Product( ch, cp ) ) );
		}

		internal static int Div( int n, int d ) => (int)(((long)n << 16) / d);

		// Reproduce FIX.ASM's integer table interpolation without per-frame arrays.
		internal static int Sin( int angle )
		{
			static int Sample( int i ) => (int)Math.Round( Math.Sin( i * Math.PI / 128 ) * 16384 );
			int k = (angle >> 8) & 255, a = Sample( k );
			return (a + (((Sample( k + 1 ) - a) * (angle & 255)) >> 8)) << 2;
		}

		internal static int Atan( int x, int y )
		{
			int length = (int)Math.Ceiling( Math.Sqrt( (long)x * x + (long)y * y ) );
			if ( length == 0 ) return 0;
			bool cosine = Math.Abs( x ) < Math.Abs( y );
			int value = Div( cosine ? x : y, length );
			int k = Math.Abs( value ) >> 8;
			int Sample( int i )
			{
				int a = (int)Math.Round( Math.Asin( i / 256.0 ) * 32768 / Math.PI );
				return cosine ? 16384 - a : a;
			}
			int a = Sample( k );
			a += ((Sample( k + 1 ) - a) * (Math.Abs( value ) & 255)) >> 8;
			if ( x < 0 ) a = 32768 - a;
			return (short)(y < 0 ? -a : a);
		}
	}

	// ENDLEVEL.C keeps separate flythrough records for the pilot and the
	// look-back camera. Only entering a new segment changes the flight step.
	internal struct TunnelFlight
	{
		internal int Segment;
		internal Point Position;
		internal Attitude Orientation;
		internal int Speed;
		Point _angles, _spin, _step;
		int _offset;
		bool _camera;

		internal static TunnelFlight Start( RetailMine mine, int segment, Point position, Attitude orientation, int side )
		{
			var track = new TunnelFlight
			{
				Segment = segment,
				Position = position,
				Orientation = orientation,
				Speed = 50 * 65536,
				_angles = orientation.Angles()
			};
			track.Aim( mine, -1, side );
			return track;
		}

		internal TunnelFlight Camera()
		{
			var camera = this;
			camera._camera = true;
			camera.Speed = 5 * Speed / 4;
			camera.Position += Orientation.Forward.Scale( 7 * 65536 );
			return camera;
		}

		internal void Move( RetailMine mine, int frame )
		{
			Position += _step.Scale( frame );
			_angles += _spin.Scale( frame );
			Orientation = Attitude.Rotate( _angles );
			int next = mine.FindSegment( Position, Segment );
			if ( next < 0 || next == Segment ) return;
			int entry = 5;
			while ( entry >= 0 && mine.GetSide( next, entry ).Child != Segment ) entry--;
			Segment = next;
			int side = entry < 0 ? -1 : Opposite( entry );
			if ( side < 0 || mine.GetSide( next, side ).Child == -1 ) side = mine.ExitSide( next, _step );
			if ( side >= 0 ) Aim( mine, entry, side );
		}

		void Aim( RetailMine mine, int entry, int side )
		{
			int up = 0, best = int.MinValue;
			for ( int i = 0; i < 6; i++ )
			{
				int dot = mine.GetSide( Segment, i ).Planes.First.Dot( Orientation.Up );
				if ( dot > best ) { best = dot; up = i; }
			}
			var dest = mine.Center( Segment, side );
			if ( _camera )
			{
				int a = -1, b = -1;
				for ( int i = 0; i < 6; i++ )
				{
					if ( i == entry || i == side || i == up || i == Opposite( up ) ) continue;
					if ( a < 0 ) a = i; else b = i;
				}
				int width = (mine.Center( Segment, a ) - mine.Center( Segment, b )).Length;
				_offset = Math.Min( width / 4, _offset + 65536 );
				dest += Orientation.Right.Scale( _offset );
			}
			var delta = dest - Position;
			int length = delta.QuickLength();
			_step = delta.Unit( length ).Scale( Speed );
			int child = mine.GetSide( Segment, side ).Child;
			// -2 is the exterior marker, never a segment index. The camera changes
			// modes immediately on entry into this last cell.
			if ( child < 0 ) { _spin = default; return; }
			var head = mine.Center( child ) - mine.Center( Segment );
			var target = Attitude.Look( head, mine.GetSide( Segment, up ).Planes.First ).Angles();
			int time = Attitude.Div( length, Speed );
			if ( time == 0 ) { _angles = target; _spin = default; return; }
			int Rate( int delta ) => Math.Clamp( Attitude.Div( (short)delta, time ), -16384, 16384 );
			var diff = target - _angles;
			_spin = new( Rate( diff.X ), Rate( diff.Y ), Rate( diff.Z ) );
		}
	}
}
