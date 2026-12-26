using System;
using Point = Descent.RetailMine.Point;
using Attitude = Descent.RetailMine.Attitude;

namespace Descent;

public enum EscapePhase { None, Tunnel, LookBack, Outside, Stopped, Finished }

// ENDLEVEL.C SHORT_SEQUENCE. A run owns two tracks. Their positions, axes and
// timers stay in Descent coordinates until the view or ship pose is requested.
internal sealed class MineEscape
{
	internal RetailMine.TunnelFlight Pilot, Camera;
	internal EscapePhase Phase { get; private set; } = EscapePhase.Tunnel;
	internal readonly Attitude Exit, Surface;
	internal readonly Point Station, Planet, Ground, Portal;
	internal readonly RetailMine.Tunnel Path;
	internal readonly int Radius;
	int _time, _bankRate;
	Point _angles;

	internal MineEscape( RetailMine mine, RetailMine.Tunnel path, MineExterior outside,
		int segment, Point position, Attitude orientation, int radius ) : this( mine, path, outside )
	{
		Radius = radius;
		Pilot = RetailMine.TunnelFlight.Start( mine, segment, position, orientation, path.FirstSide );
	}

	internal MineEscape( RetailMine mine, RetailMine.Tunnel path, MineExterior outside )
	{
		Path = path;
		int last = path.Last;
		var center = mine.Center( last );
		Exit = Attitude.Look( mine.Center( last, 4 ) - mine.Center( last, 5 ), mine.Center( last, 1 ) - mine.Center( last, 3 ) );
		Portal = mine.Center( last, path.ExitSide );
		Ground = center - Exit.Up.Scale( 20 * 65536 );
		static int Angle( int degrees ) => degrees * 65536 / 360;
		Point World( Attitude a, Point p ) => a.Right.Scale( p.X ) + a.Up.Scale( p.Y ) + a.Forward.Scale( p.Z );
		var tilt = Attitude.Rotate( new Point( -0xa00, 0, Angle( outside.Heading ) ) );
		Surface = new( World( Exit, new( tilt.Right.X, tilt.Up.X, tilt.Forward.X ) ),
			World( Exit, new( tilt.Right.Y, tilt.Up.Y, tilt.Forward.Y ) ),
			World( Exit, new( tilt.Right.Z, tilt.Up.Z, tilt.Forward.Z ) ) );
		Point Sky( int head, int pitch ) => center + World( Surface, Attitude.Rotate( new( -Angle( pitch ), 0, Angle( head ) ) ).Forward ).Scale( 1024 * 65536 );
		Station = Sky( outside.StationHeading, outside.StationPitch );
		Planet = Sky( outside.PlanetHeading, outside.PlanetPitch );
	}

	internal bool Walking { get; init; }
	internal int FallingTicks;
	internal bool Landed { get; set; }
	internal Point Eye => Phase == EscapePhase.Tunnel ? Pilot.Position + Pilot.Orientation.Forward.Scale( Radius * 3 / 4 ) : Camera.Position;
	internal Attitude View => Phase switch
	{
		EscapePhase.Tunnel => Pilot.Orientation,
		EscapePhase.LookBack => Reverse( Camera.Orientation ),
		_ => Camera.Orientation
	};
	static Attitude Reverse( Attitude a ) => new( default( Point ) - a.Right, a.Up, default( Point ) - a.Forward );

	internal void Tick( RetailMine mine )
	{
		const int dt = MineClock.Frame;
		switch ( Phase )
		{
			case EscapePhase.Tunnel:
				Pilot.Move( mine, dt );
				if ( Pilot.Segment != Path.Transition ) break;
				Camera = Pilot.Camera();
				Phase = EscapePhase.LookBack;
				_time = 2 * 65536;
				break;
			case EscapePhase.LookBack:
				Pilot.Move( mine, dt );
				Camera.Move( mine, dt );
				if ( _time > 0 && (_time -= dt) < 0 ) Camera.Speed = Pilot.Speed;
				if ( Camera.Segment != Path.Last ) break;
				Phase = EscapePhase.Outside;
				_time = 2 * 65536;
				Camera.Orientation = Reverse( Camera.Orientation );
				_bankRate = (-Exit.Angles().Y - Camera.Orientation.Angles().Y) / 2;
				break;
			case EscapePhase.Outside:
				Pilot.Position += Pilot.Orientation.Forward.Scale( 50 * dt );
				if ( Walking && (Pilot.Position - Portal).Dot( Exit.Forward ) > 0 ) FallingTicks++;
				Camera.Position += Camera.Orientation.Forward.Scale( -100 * dt ) + Camera.Orientation.Up.Scale( -5 * dt );
				Camera.Orientation = Attitude.Rotate( Camera.Orientation.Angles() + new Point( 0, _bankRate >> 6, 0 ) );
				if ( (_time -= dt) >= 0 ) break;
				if ( Walking )
				{
					if ( FallingTicks >= MineClock.Hz * 3 / 2 || _time <= -3 * 65536 ) Phase = EscapePhase.Finished;
					break;
				}
				Phase = EscapePhase.Stopped;
				_angles = Pilot.Orientation.Angles();
				_time = 3 * 65536;
				break;
			case EscapePhase.Stopped:
				var goal = Station - Pilot.Position;
				var target = Attitude.Look( goal, new( 0, 65536, 0 ) ).Angles();
				_angles = Chase( _angles, new( target.X, 0, target.Z ) );
				Pilot.Orientation = Attitude.Rotate( _angles );
				Pilot.Position += Pilot.Orientation.Forward.Scale( 50 * dt );
				if ( (_time -= dt) < 0 ) Phase = EscapePhase.Finished;
				break;
		}
	}

	static Point Chase( Point current, Point target )
	{
		static Point Wrap( Point p ) => new( (short)p.X, (short)p.Y, (short)p.Z );
		static int Total( Point p ) => Math.Abs( p.X ) + Math.Abs( p.Y ) + Math.Abs( p.Z );
		var alt = Wrap( new Point( 32768 - current.X, current.Y + 32768, current.Z + 32768 ) );
		var diff = Wrap( target - current );
		var other = Wrap( target - alt );
		if ( Total( other ) < Total( diff ) ) { current = alt; diff = other; }
		const int step = 0x1000 / MineClock.Hz;
		return Wrap( current + new Point( Math.Clamp( diff.X, -step, step ), Math.Clamp( diff.Y, -step, step ), Math.Clamp( diff.Z, -step, step ) ) );
	}
}
