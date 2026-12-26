using System;

namespace ShadowsOfTheEmpire;

internal enum PilotMode { Snowspeeder, Swoop, Turret, Flight }

// Input is a single local frame. Only the seat owner should sample it.
// Use and View are edges, never substitute them for held buttons.
internal readonly record struct PilotFrame( float Dx, float Dy, bool Forward, bool Backward,
	bool Left, bool Right, bool Primary, bool Secondary, bool Run, bool Use, bool View )
{
#if SANDBOX
	internal static PilotFrame Capture()
	{
		var delta = Sandbox.Input.MouseDelta;
		return new( delta.x, delta.y, Sandbox.Input.Down( "Forward" ), Sandbox.Input.Down( "Backward" ),
			Sandbox.Input.Down( "Left" ), Sandbox.Input.Down( "Right" ), Sandbox.Input.Down( "attack1" ),
			Sandbox.Input.Down( "attack2" ), Sandbox.Input.Down( "Run" ), Sandbox.Input.Pressed( "Use" ),
			Sandbox.Input.Pressed( "View" ) );
	}
#endif

	// 4A9B46, 4AA250, 4A94B0 and 41CD28. Mouse channels bypass joystick shaping.
	static float Axis( float delta, float reciprocal, int factor )
	{
		float channel = delta * reciprocal;
		return Math.Abs( channel ) > 0.00001f ? Math.Clamp( channel * factor, -0.87f, 0.87f ) : 0;
	}

	internal PilotInput Map( PilotMode mode, bool accumulate = false )
	{
		PilotKey keys = 0;
		if ( Left ) keys |= PilotKey.Left;
		if ( Right ) keys |= PilotKey.Right;
		if ( View ) keys |= PilotKey.View;
		switch ( mode )
		{
			case PilotMode.Snowspeeder:
			case PilotMode.Flight:
				if ( Forward ) keys |= PilotKey.Z;
				if ( Backward ) keys |= PilotKey.A;
				if ( Primary ) keys |= PilotKey.X;
				if ( Secondary ) keys |= PilotKey.C;
				if ( mode == PilotMode.Flight && Run ) keys |= PilotKey.Q;
				break;
			case PilotMode.Swoop:
				if ( Forward ) keys |= PilotKey.Z;
				if ( Backward ) keys |= PilotKey.X;
				if ( Primary ) keys |= PilotKey.KickLeft;
				if ( Secondary ) keys |= PilotKey.KickRight;
				break;
			case PilotMode.Turret:
				if ( Forward ) keys |= PilotKey.Up;
				if ( Backward ) keys |= PilotKey.Down;
				if ( Primary ) keys |= PilotKey.X;
				if ( Secondary ) keys |= PilotKey.C;
				break;
			default: throw new ArgumentOutOfRangeException( nameof( mode ) );
		}
		if ( accumulate ) return new( keys, Dx*(1f/250)*20, Dy*(1f/200)*-20, Use );
		return new( keys, Axis( Dx, 1f / 250, 20 ), Axis( Dy, 1f / 200, -20 ), Use );
	}
}

// Accumulate unclipped displacement over each 60 Hz control interval.
// Keep partial input with the clock, never with held buttons.
internal struct PilotClock
{
	double phase, x, y;
	internal float Fraction => (float)phase;
	internal void ClearMouse() => x = y = 0;

	internal bool Next( ref double ticks, ref PilotInput sample, out PilotInput result )
	{
		result = default;
		if ( ticks <= 0 ) return false;
		double take = Math.Min( ticks, 1 - phase );
		float dx = (float)(sample.X * (take/ticks)), dy = (float)(sample.Y * (take/ticks));
		x += dx;
		y += dy;
		phase += take;
		ticks -= take;
		sample = sample with { X = sample.X-dx, Y = sample.Y-dy };
		if ( phase < 1 - 1e-7 ) return false;
		result = sample with { X = Limit(x), Y = Limit(y) };
		phase = 0;
		ClearMouse();
		return true;
	}

	static float Limit( double value ) => Math.Abs(value) <= .0002 ? 0 : (float)Math.Clamp(value,-.87,.87);
}

// PC Standard table at 4C4F00. Names refer to the original layout.
[Flags]
internal enum PilotKey
{
	C = 0x20, View = 0x40, Q = 0x80, KickRight = 0x100, A = 0x200,
	Space = 0x400, Z = 0x800, X = 0x1000, Up = 0x4000, Down = 0x8000,
	Left = 0x10000, Right = 0x20000, KickLeft = 0x80000
}

internal readonly record struct PilotInput( PilotKey Keys, float X, float Y, bool Use )
{
	internal bool Held( PilotKey mask ) => (Keys & mask) != 0;
	internal bool Roll => Held( PilotKey.Z | PilotKey.Q );
	internal bool Harpoon => Held( PilotKey.C | PilotKey.Space );
	internal bool FlightSecondary => Held( PilotKey.C | PilotKey.Space );
	internal bool TurretSecondary => Held( PilotKey.C | PilotKey.Z );
}

// All methods consume exactly one PC update. The caller owns time, gates and motion state.
// No seat, registration, world transform, or guessed integration rate here.
internal static class PilotMotion
{
	// The second comparison re-reads the result of the first. With positive
	// acceleration and braking limits the pair always returns the target.
	internal static float SpeederSpeed( PilotInput input, int state, bool inhibited, bool reduced, bool stopped )
	{
		if ( stopped || state is 4 or 6 ) return 0;
		float target = 120;
		if ( state != 2 && !inhibited )
		{
			if ( input.Held( PilotKey.A ) ) target = 70;
			if ( input.Held( PilotKey.Z ) ) target += 70;
		}
		return reduced ? (float)(target * 0.6) : target;
	}

	// 419D08. Jedi free flight only. Attached Stft follows the path matrix.
	internal static float FlightSpeed( PilotInput input, float speed, int state, bool special, bool active )
	{
		if ( special && (!active || state is 5 or 6) ) return 0.01f;
		if ( state == 6 ) return 5;
		bool fast = input.Held( PilotKey.Z ), slow = input.Held( PilotKey.A );
		float goal = fast == slow ? 425 : fast ? 500 : 350;
		return Math.Clamp( (float)(speed + (goal - (double)speed) * 0.2), 350, 500 );
	}

	// Intermediate requests at 41A024..41A295, Standard, normal ship.
	internal static (float Turn, float Bank, float Pitch) FlightRates( PilotInput input )
	{
		float x = input.Held( PilotKey.Right ) ? 1 : input.Held( PilotKey.Left ) ? -1 :
			Math.Abs( input.X ) > 0.2 ? (float)(input.X * 1.2) : 0;
		float pitch = Math.Abs( input.Y ) > 0.2 ? (float)(input.Y * 1.2 * -100) : 0;
		if ( input.Held( PilotKey.Down ) ) pitch += 100;
		if ( input.Held( PilotKey.Up ) ) pitch -= 100;
		return input.Roll ? (0, 120 * x, pitch) : (-80 * x, 80 * x, pitch + Math.Abs( x ) * 8);
	}
}

internal struct SwoopDrive
{
	internal float Coefficient;
	internal int ForwardBlock, ReverseBlock;

	internal void Step( PilotInput input, float dt, int state, float startClock )
	{
		float next = Coefficient;
		if ( ForwardBlock <= 0 && input.Held( PilotKey.Z ) ) next = (float)(next + dt * 0.2);
		else if ( ReverseBlock <= 0 && input.Held( PilotKey.X ) ) next = (float)(next - dt * 0.4);
		else
		{
			if ( next > 0.075 ) next = (float)(next - dt * 0.05);
			if ( next < 0 ) next = (float)(next + dt * 0.05);
		}
		next = startClock >= 0 ? 0.03f : Math.Clamp( next, -0.05f, 0.25f );
		Coefficient = state is 4 or 6 ? 0 : (float)((Coefficient + (double)next) * 0.5);
		if ( ForwardBlock > 0 ) ForwardBlock--;
		if ( ReverseBlock > 0 ) ReverseBlock--;
	}
}

internal struct TurretAim
{
	internal float Yaw, Pitch, Rate;

	// 404A7E..404C82. Analog takes priority independently on each axis.
	internal void Step( PilotInput input, float dt, bool enabled, bool inverted )
	{
		if ( !enabled ) return;
		if ( Math.Abs( input.X ) > 0.05 ) Rate = (float)(Rate * 0.75 - input.X * 30.0);
		else if ( input.Held( PilotKey.Left | PilotKey.Right ) )
			Rate = (float)(Rate * (double)0.45f + (input.Held( PilotKey.Left ) ? 25 : -25));
		else
		{
			Rate *= 0.8f;
			if ( Math.Abs( Rate ) < 2 ) Rate = 0;
		}
		Yaw = (float)(Yaw + Rate * 2.0 * dt);
		if ( Yaw > 180 ) Yaw -= 360;
		if ( Yaw < -180 ) Yaw += 360;
		float vertical = Math.Abs( input.Y ) > 0.2 ? -50 * input.Y :
			input.Held( PilotKey.Down ) ? 20 : input.Held( PilotKey.Up ) ? -20 : 0;
		Pitch = Math.Clamp( (float)(Pitch + vertical * (inverted ? -2.0 : 2.0) * dt), -60, 60 );
	}
}

// Range controls. Mouse deltas are displacements, keyboard steering is a rate.
internal struct SpeederView
{
	internal float Yaw, Pitch, GoalYaw, GoalPitch;
	float keyRate;

	internal void Look( float yaw, float pitch )
	{
		GoalYaw = (GoalYaw + yaw) % 360;
		GoalPitch = Math.Clamp( GoalPitch - pitch, -85, 85 );
	}

	internal void Advance( PilotInput input, float dt )
	{
		int axis = (input.Held( PilotKey.Left ) ? 1 : 0) - (input.Held( PilotKey.Right ) ? 1 : 0);
		// Integrate a filtered rate analytically, including the tail after release.
		float desired = 70 * axis;
		float change = (desired - keyRate) * (1 - MathF.Exp( -16 * dt ));
		float step = desired * dt - change / 16;
		keyRate += change;
		float weight = 1 - MathF.Exp( -25 * dt );
		float error = (GoalYaw - Yaw) % 360;
		if ( error > 180 ) error -= 360;
		if ( error < -180 ) error += 360;
		Yaw = (Yaw + error * weight + step) % 360;
		GoalYaw = (GoalYaw + step) % 360;
		Pitch += (GoalPitch - Pitch) * weight;
	}

	internal static float Throttle( float speed, PilotInput input, float dt )
	{
		float target = PilotMotion.SpeederSpeed( input, 0, false, false, false );
		return speed + (target - speed) * (1 - MathF.Exp( -10 * dt ));
	}
}

// Normal player flight branch only, before altitude, tow, collision and matrix updates.
// PC fields +14/+18/+1C are native angles. +1E0/+1E4 are transient offsets.
internal struct SpeederAttitude
{
	internal float Heading, Pitch, Bank, BankOffset, PitchOffset;

	// Sandbox aim adaptation. The PC integrator changes bank by (turn-bank)*dt
	// and heading by -(0.8*bank+0.2*turn)*dt. Account for the remaining
	// bank before requesting a turn so the nose settles at the selected yaw.
	internal void Aim( PilotInput input, float yaw, float pitch, float? boundaryTurn = null )
	{
		float error = (Heading - yaw + 180) % 360;
		if ( error < 0 ) error += 360;
		error -= 180;
		float turn = Math.Clamp( 5 * (error - 0.8f * Bank), -85.26f, 85.26f );
		float climb = 5 * (pitch - Pitch) + 1 + (Math.Abs( Pitch ) > 10 ? Pitch : 0);
		StepFree( input, false, true, false, boundaryTurn ?? turn, Math.Clamp( climb, -30.45f, 30.45f ) );
	}

	internal void StepFree( PilotInput input, bool inhibited, bool digitalBlocked, bool inverted, float? steer = null, float? elevation = null )
	{
		float turn = 0, climb = 0;
		if ( !inhibited )
		{
			if ( steer.HasValue ) turn = steer.Value;
			else if ( Math.Abs( input.X ) > 0.2 ) turn = (float)(input.X * 1.4 * 70);
			// Standard S is read by both side brakes. Left overrides the first addition.
			if ( !digitalBlocked && input.Held( PilotKey.Right ) ) turn = 70;
			if ( input.Held( PilotKey.A ) ) turn += 10;
			if ( !digitalBlocked && input.Held( PilotKey.Left ) ) turn = -70;
			if ( input.Held( PilotKey.A ) ) turn -= 10;
			if ( elevation.HasValue ) climb = elevation.Value;
			else if ( Math.Abs( input.Y ) > 0.2 ) climb = (float)(input.Y * 1.4 * -25);
			if ( !digitalBlocked && input.Held( PilotKey.Down ) ) climb = 25;
			if ( !digitalBlocked && input.Held( PilotKey.Up ) ) climb = -25;
			if ( inverted ) climb = -climb;
			climb -= 1;
		}
		turn += BankOffset;
		climb += PitchOffset;
		BankOffset -= Math.Clamp( BankOffset, -80, 80 );
		PitchOffset -= Math.Clamp( PitchOffset, -20, 20 );
		Bank = (float)(Bank + (turn - (double)Bank) * 0.2f);
		Heading = (float)(Heading - Bank * (double)0.2f);
		if ( Math.Abs( Pitch ) > 10 ) climb -= Pitch;
		Pitch = (float)(Pitch + climb * (double)0.2f);
	}
}

// +1C affects +14 before lateral displacement is added. Keep angles per bike.
internal struct SwoopAttitude
{
	internal float Heading, Pitch, Bank;

	internal void Step( PilotInput input, int state, float startClock, float baseHeading, float slope, float lateral )
	{
		float target = 0;
		if ( state == 0 && startClock < 0 )
		{
			if ( Math.Abs( input.X ) > 0.2 ) target = Math.Clamp( input.X * Math.Abs( input.X ), -1, 1 ) * 30;
			if ( input.Held( PilotKey.Left ) ) target = -15;
			if ( input.Held( PilotKey.Right ) ) target = 15;
		}
		Bank = startClock >= 0 ? 0 : (float)(Bank + (target - (double)Bank) * 0.2f);
		Heading = startClock >= 0 ? 180 : baseHeading - Bank;
		Bank = (float)(Bank + lateral * 4.0);
		Pitch = (float)(slope - (double)slope * 0.15f);
	}
}

// DATA17 player branch, with the race start gate already open in Sandbox.
internal struct SwoopMotion
{
	internal SwoopDrive Drive;
	internal SwoopAttitude Attitude;
	internal float Kick, FrontLift, RearLift;
	internal bool Latched;
	float from, to, blend;
	internal float RiderFrame => to == 0 ? 1.5f : from + (to-from)*blend;

	// 436BF1–4370A0. Turning and the side attack select the same two lean poses.
	void Animate( PilotInput input, float dt )
	{
		float next = Speed < 0 ? 4 :
			Attitude.Bank < -5 || Kick < -0.1f ? 1 :
			Attitude.Bank > 5 || Kick > 0.1f ? 2 :
			input.Held( PilotKey.X ) ? 3 : 0;
		if ( next != 0 && next == to )
			blend = Math.Min( 0.95f, blend + dt*(next == 4 ? 1 : 4) );
		else
		{
			blend = Math.Max( 0, blend - dt*(next is 0 or 4 ? 2 : 4) );
			if ( blend < 0.05f )
			{
				from = next >= 3 ? 3.5f : 1.5f;
				to = next == 0 ? 1 : next;
			}
		}
	}
	internal float Speed => Drive.Coefficient * 280f;
	internal float EnginePitch => Math.Max( 0.05f, 0.1f - Math.Abs( Attitude.Bank ) * 0.001f + Math.Abs( Speed ) * 0.005f );

	internal void Step( PilotInput command, float dt, float slope )
	{
		AdvanceDrive( command, dt, 0, -1 );
		Steer( command, dt, slope, 0, -1 );
	}

	internal void AdvanceDrive( PilotInput command, float dt, float airborne, float gate )
	{
		bool left = command.Held( PilotKey.KickLeft ), right = command.Held( PilotKey.KickRight );
		if ( !left && !right ) Latched = false;
		if ( !Latched && left != right && Drive.Coefficient > 0.045f )
		{
			if ( right && Kick >= 0 ) Kick += dt*8;
			if ( left && Kick <= 0 ) Kick -= dt*8;
		}
		if ( Math.Abs( Kick ) > 1 ) Latched = true;
		Kick = Math.Abs( Kick ) < 0.01f ? 0 : Math.Clamp( Kick, -1, 1 ) * 0.8f;
		float previous = Speed;
		Drive.Step( command, dt, 0, gate );
		Animate( command, dt );
		float front = FrontLift, rear = RearLift;
		if ( command.Held( PilotKey.Z ) && Speed > previous ) front += 2*dt;
		else front = Math.Min( front, 1 );
		float axis = (Drive.Coefficient > 0.06f ? command.Y : 0) + 0.05f;
		front -= 0.5f * axis;
		if ( command.Y < 0 || front <= 0.55f ) rear -= axis * 0.2f;
		if ( front > 0.5f ) front -= dt*0.1f;
		if ( rear > 0.5f ) rear -= dt*0.1f;
		if ( airborne > .1f ) front = .5f;
		FrontLift = (FrontLift + Math.Clamp( front, 0.5f, 1.5f ))*0.5f;
		RearLift = (RearLift + Math.Clamp( rear, 0.5f, 1f ))*0.5f;
		if ( gate >= 0 ) FrontLift = RearLift = .5f;
	}

	internal void Steer( PilotInput command, float dt, float slope, float lateral, float gate )
	{
		var before = Attitude;
		Attitude.Step( command, 0, gate, before.Heading, slope, lateral );
		float turn = Attitude.Heading-before.Heading;
		if ( turn > 180 ) turn -= 360;
		if ( turn < -180 ) turn += 360;
		Attitude.Heading = before.Heading + turn*8*dt;
		Attitude.Pitch = before.Pitch + (Attitude.Pitch-before.Pitch)*8*dt;
		Attitude.Bank = before.Bank + (Attitude.Bank-before.Bank)*30*dt;
		if ( Math.Abs( Attitude.Bank ) < 0.1f ) Attitude.Bank = 0;
		if ( Math.Abs( Attitude.Pitch ) < 0.1f ) Attitude.Pitch = 0;
	}
}
