using System;
using Sandbox;

namespace ShadowsOfTheEmpire;

internal sealed partial class RaceRivals
{
	const float Units = PcMeshes.SwoopScale;
	readonly LevelData.RivalData source;
	readonly GameObject[] bikes;
	readonly Rider[] riders = new Rider[11];
	float shove, departure, rearTime, frontTime, shift, bend, bank;

	struct Rider
	{
		internal RivalRoute Route;
		internal int State, Region;
		internal bool Linked, Leaving;
		internal float Drive, Front, Rear, Dying, Timer;
		internal Vector3 Position, Forward;
	}

	internal RaceRivals( LevelData.RivalData source, GameObject[] bikes )
	{
		this.source = source;
		this.bikes = bikes;
		for ( int i = 1; i < 11; ++i )
		{
			var start = source.Starts[i];
			riders[i] = new Rider { Region = -1, Linked = i >= 2, Drive = start.Drive, Position = start.Position,
				Forward = start.Forward, Route = start.Route };
			bikes[i].Enabled = true;
		}
	}
	internal void Follow( GameObject player ) => bikes[0] = player;
	internal int State( int slot ) => riders[slot].State;
	internal float RollAngle( int slot ) => bikes[slot].LocalRotation.Angles().roll;
	internal int Region( int slot ) => riders[slot].Region;
	internal bool IsLinked( int slot ) => riders[slot].Linked;
	internal bool GluePending()
	{
		for ( int i = 1; i < 11; ++i )
			if ( riders[i].Linked && riders[i].State != 6 ) return true;
		return false;
	}
	internal void MarkReleased( int slot )
	{
		riders[slot].Leaving = true;
		departure = 0;
	}

	internal static float Pace( Vector3 rival, Vector3 forward, Vector3 player, Vector3 look, float drive )
	{
		var error = (rival - forward * 5) - (player + look * 5);
		return Math.Clamp( drive - forward.Dot( error ) * (1f / 300), .11f, .45f );
	}
	internal static void Decay( ref float amount, ref float clock, float dt )
	{
		amount = Math.Clamp( amount, -1.5f, 1.5f );
		amount = Math.Abs( amount ) < .1 ? 0 : amount + (amount > 0 ? -.5f : .5f) * dt;
		if ( Math.Abs( amount ) < .2 ) clock = 0;
	}

	void Wreck( int slot, bool broadcast )
	{
		ref var r = ref riders[slot];
		if ( r.State is 4 or 6 ) return;
		StopMotor( slot );
		if ( broadcast )
		{
			shove = 0;
			Scream( slot );
		}
		r.State = 4;
		// 43A685 hides the model immediately, while Glu? remains live.
		bikes[slot].Enabled = false;
		r.Dying = .5f;
		Explode( slot );
		// 43A77C compares +110 with the sender. No recursive release.
		if ( !broadcast || slot == 10 ) return;
		riders[slot + 1].Linked = false;
		riders[slot + 1].Drive = .11f;
	}

	internal void Step( RaceWorld world, float dt, float speed, float kick, ref float side,
		out bool crash, ref Vector3 frontPc, ref Vector3 rearPc )
	{
		crash = false;
		if ( !Networking.IsHost || dt <= 0 ) return;
		AdvanceEffects( dt );
		var course = bikes[1].Parent.WorldTransform;
		var player = course.PointToLocal( bikes[0].WorldPosition ) / Units;
		var look = course.Rotation.Inverse * bikes[0].WorldRotation.Forward;
		crash = Touch( player, look, dt, kick, ref side, ref frontPc, ref rearPc );
		AdvanceSlots( world, dt, player, speed );
	}

	internal bool Touch( Vector3 player, Vector3 look, float dt, float kick, ref float side, ref Vector3 frontPc, ref Vector3 rearPc )
	{
		bool crash = false;
		for ( int i = 1; i < 11; ++i )
		{
			ref var r = ref riders[i];
			if ( r.State is 4 or 6 ) continue;
			if ( Overlap( i, player, look, ref frontPc, ref rearPc, dt, kick, ref side ) )
			{
				crash = true;
				Wreck( i, false );
			}
		}
		return crash;
	}

	internal void AdvanceWrecks( RaceWorld world, float dt )
	{
		AdvanceEffects( dt );
		AdvanceSlots( world, dt, bikes[1].Parent.WorldTransform.PointToLocal( bikes[0].WorldPosition ) / Units, 0 );
	}

	void AdvanceSlots( RaceWorld world, float dt, Vector3 player, float speed )
	{
		var look = bikes[1].Parent.WorldRotation.Inverse * bikes[0].WorldRotation.Forward;
		for ( int i = 1; i < 11; ++i )
		{
			ref var r = ref riders[i];
			if ( r.State == 6 ) continue;
			r.Timer += dt;
			if ( r.Timer > (1 + Roll()) * .3 ) r.Timer = 0;
			if ( r.State == 4 )
			{
				r.Dying += dt;
				if ( Roll() > .5f ) Flash( i, 2 );
				if ( r.Dying > 2.5f )
				{
					r.State = 6;
					r.Dying = 0;
					bikes[i].Enabled = false;
				}
				continue;
			}
			if ( r.Leaving ) { Leave( world, i, dt, player ); continue; }
			Decay( ref r.Rear, ref rearTime, dt );
			Decay( ref r.Front, ref frontTime, dt );
			if ( r.Linked )
			{
				ref var parent = ref riders[i - 1];
				r.Route.Follow( parent.Route );
				r.Drive = source.Starts[i].Gap / dt;
				if ( !parent.Linked ) r.Drive *= 2;
				r.Front = 0;
			}
			else if ( shove > 0 ) shove -= .1f * dt;
			var old = r.Position;
			r.Route.Advance( source.Nodes, r.Drive, dt, out r.Position, out r.Forward, out var up );
			var pose = Rotation.LookAt( r.Forward, up );
			if ( r.Front != 0 || r.Rear != 0 )
			{
				// 435A2B uses globals shared across the entire ordered chain.
				rearTime += dt;
				frontTime += dt;
				float a = r.Front * MathF.Sin( rearTime * 2 * MathF.PI );
				float b = r.Rear * MathF.Sin( frontTime * 2 * MathF.PI );
				shift = (shift + 2.75f * a + 1.75f * b) * .5f;
				bend = (bend - 45 * a + 45 * b) * .5f;
				bank = (bank - 50 * a + 50 * b) * .5f;
				r.Position -= pose.Left.WithZ( 0 ).Normal * shift;
				pose = Rotation.FromYaw( bend ) * pose * Rotation.FromRoll( -bank );
				r.Forward = pose.Forward;
				if ( Impact( world, old + r.Forward * 1.5f, r.Region ) )
				{
					Bump( i );
					if ( !r.Linked ) Wreck( i, true );
				}
			}
			bikes[i].LocalPosition = r.Position * Units;
			bikes[i].LocalRotation = pose;
			r.Region = world.Region( r.Position, r.Region );
			bikes[i].Enabled = r.Region >= 0 && r.State != 4;
			if ( pose.Up.z < .95 ) Roll();
			if ( r.State != 4 ) Motor( i, player );
			if ( !r.Linked ) r.Drive = Pace( r.Position, r.Forward, player, look, speed / 280 );
		}
	}

	static bool Impact( RaceWorld world, Vector3 probe, int region )
	{
		var solved = probe;
		world.Contact( ref solved, region, 1 );
		return (solved - probe).WithZ( 0 ).LengthSquared >= .04;
	}

	void Leave( RaceWorld world, int slot, float dt, Vector3 player )
	{
		ref var r = ref riders[slot];
		departure += dt;
		r.Route.Advance( source.Nodes, r.Drive, dt, out _, out _, out _ );
		Vector3 old = r.Position;
		r.Position += r.Forward.WithZ( 0 ).Normal.WithZ( -.01f ) * (300 * r.Drive * dt);
		var angles = bikes[slot].LocalRotation.Angles();
		float sign = (r.Region & 1) == 1 ? 1 : -1;
		angles.yaw -= sign * 70 * dt;
		angles.roll = Math.Clamp( angles.roll + sign * 80 * dt, -150, 150 );
		bikes[slot].LocalRotation = angles.ToRotation();
		bikes[slot].LocalPosition = r.Position * Units;
		r.Forward = bikes[slot].LocalRotation.Forward;
		r.Region = world.Region( r.Position, r.Region );
		if ( departure > 10 || r.Region < 0 || (world.RegionCenter( r.Region ) - r.Position).Length > 200 || r.Position.z < -200 )
		{
			Wreck( slot, true );
			return;
		}
		Motor( slot, player );
		var probe = r.Position + r.Forward * 1.5f;
		if ( world.Trace( probe, old, r.Region ) ) { Wreck( slot, true ); return; }
		if ( Impact( world, probe, r.Region ) )
		{
			Bump( slot );
			if ( !r.Linked ) Wreck( slot, true );
		}
	}

	bool Overlap( int slot, Vector3 center, Vector3 look, ref Vector3 front, ref Vector3 rear,
		float dt, float kick, ref float side )
	{
		ref var r = ref riders[slot];
		var f = r.Position + r.Forward * 1.5f;
		var b = r.Position - r.Forward * 1.5f;
		int flags = 0;
		for ( int check = 0; check < 7; ++check )
		{
			var delta = check switch
			{
				0 => r.Position - center, 1 => r.Position - front, 2 => r.Position - rear,
				3 => b - front, 4 => f - rear, 5 => f - front, _ => b - rear
			};
			float squared = delta.LengthSquared;
			if ( squared >= 4 || squared <= 0 ) continue;
			if ( check >= 3 ) ++flags;
			Bump( slot );
			if ( check < 3 && Roll() > .9 ) Scream( slot );
			Clash( slot );
			var normal = delta.WithZ( 0 ).Normal;
			var offset = normal * (MathF.Sqrt( squared ) - 2);
			front += offset;
			rear += offset;
			side = -.9f * normal.Cross( look ).z;
			float force = normal.Cross( r.Forward ).z * dt;
			bool boot = Math.Abs( kick ) > .2;
			if ( check == 3 ) { r.Rear = force * 6.4f; continue; }
			force *= 8 * (boot ? 2.4f : 1.4f);
			if ( check == 6 ) { r.Rear = force; continue; }
			r.Front = force;
			shove += dt;
			if ( boot ) shove += dt;
			if ( shove > 4.75f ) MarkReleased( slot );
		}
		return flags == 4;
	}
}
