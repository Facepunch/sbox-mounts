using System;

namespace Wolf3D;

// sh_wolf3d_projectiles.lua DOSAim / DOSProjectileDelta, mirrored WL6 floor.
internal enum Missile { Needle, Rocket, Fire, SpearRocket, HeavyRocket, Spark }

internal struct DosProjectile
{
	static ReadOnlySpan<ushort> Quarter => [
		0,1143,2287,3429,4571,5711,6850,7986,9120,10252,11380,12504,
		13625,14742,15854,16961,18064,19160,20251,21336,22414,23486,24550,25606,
		26655,27696,28729,29752,30767,31772,32767,33753,34728,35693,36647,37589,
		38521,39440,40347,41243,42125,42995,43852,44695,45525,46340,47142,47930,
		48702,49460,50203,50931,51643,52339,53019,53683,54331,54963,55577,56175,
		56755,57319,57864,58393,58903,59395,59870,60326,60763,61183,61583,61965,
		62328,62672,62997,63302,63589,63856,64103,64331,64540,64729,64898,65047,
		65176,65286,65376,65446,65496,65526,65535
	];

	static int Sin( int a )
	{
		a %= 360;
		return a <= 90 ? Quarter[a] : a <= 180 ? Quarter[180 - a] : a <= 270 ? -Quarter[a - 180] : -Quarter[360 - a];
	}

	internal readonly Missile Kind;
	readonly int cosine, sine, xSign;
	readonly double horizontal, pitch;
	internal int X, Y, Z, Phase, Remaining;
	internal DosProjectile( Missile kind, double x, double y, double z, bool mirrored = true )
	{
		Kind = kind;
		xSign = mirrored ? -1 : 1;
		var angle = Math.Atan2( -y, x * xSign ) * 180 / Math.PI;
		int a = (int)Math.Floor( angle < 0 ? angle + 360 : angle );
		cosine = Sin( a + 90 );
		sine = Sin( a );
		horizontal = Math.Sqrt( x * x + y * y );
		if ( Math.Abs( horizontal - 1 ) < 1e-12 ) horizontal = 1;
		pitch = z;
		Remaining = 1;
	}

	internal readonly float Yaw => (float)(Math.Atan2( -sine, xSign * cosine ) * 180 / Math.PI);
	internal readonly bool Rocket => Kind is Missile.Rocket or Missile.HeavyRocket or Missile.SpearRocket;
	internal readonly int Page => Kind switch { Missile.SpearRocket => 292, Missile.HeavyRocket => 307, Missile.Spark => 322 + Phase, Missile.Needle => 317 + Phase, Missile.Fire => 326 + Phase, _ => 370 };
	internal readonly int Damage( int roll ) => (roll >> 3) + (Kind == Missile.Needle ? 20 : Rocket || Kind == Missile.Spark ? 30 : 0);

	// ServiceDOSProjectile calls T_Projectile once per fire transition, even
	// when multiple transitions occur. Check collision after EACH such move.
	internal int BeginFrame( int tics, out int smoke )
	{
		int transitions = 0;
		Remaining -= tics;
		while ( Remaining <= 0 )
		{
			Remaining += Rocket ? 3 : 6;
			transitions++;
		}
		smoke = Rocket ? transitions : 0;
		Phase = (Phase + transitions) % (Kind is Missile.Needle or Missile.Spark ? 4 : Kind == Missile.Fire ? 2 : 1);
		return Kind == Missile.Fire ? transitions : 1;
	}

	internal void Move( int tics )
	{
		int travel = (Kind == Missile.Fire ? 4608 : 8192) * tics;
		long speed = (long)(travel * horizontal);
		// Signed truncation and one-sided clamp precede X mirroring.
		X += xSign * Math.Min( 65536, (int)(speed * cosine / 65536) );
		Y += Math.Min( 65536, (int)(-speed * sine / 65536) );
		Z += (int)(travel * pitch);
	}
}
