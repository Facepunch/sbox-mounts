using System;
using System.Buffers.Binary;

namespace Descent;

/// <summary>
/// One robot_info record (ROBOT.H), 486 bytes packed. Offsets were checked against the Steam PIG:
/// the trailing always_0xabcd sentinel lands on every record, and robot 0 matches the addon's
/// Medium Hulk profile (model 0, weapon 22, strength 100, 2 guns). Fix values are kept as raw
/// 16.16 integers converted with <see cref="Fix"/> so no precision is lost before the NPC layer applies the addon's rules.
/// </summary>
internal sealed class RobotInfo
{
	internal const int Difficulties = 5; // NDL, Trainee..Insane

	public int ModelNumber, GunCount;
	public Vector3[] GunPoints = new Vector3[8];   // Descent units, Descent axes (x right, y up, z forward)
	public byte[] GunSubmodels = new byte[8];
	public short Explosion1VClip, Explosion1Sound, Explosion2VClip, Explosion2Sound, WeaponType;
	public sbyte ContainsId, ContainsCount, ContainsProbability, ContainsType;
	public int ScoreValue;
	public float Lighting, Strength, Mass, Drag;
	public float[] FieldOfView = new float[Difficulties], FiringWait = new float[Difficulties], TurnTime = new float[Difficulties],
		FirePower = new float[Difficulties], Shield = new float[Difficulties], MaxSpeed = new float[Difficulties], CircleDistance = new float[Difficulties];
	public byte[] RapidFireCount = new byte[Difficulties], EvadeSpeed = new byte[Difficulties];
	public sbyte CloakType, AttackType, BossFlag;
	public byte SeeSound, AttackSound, ClawSound;
	/// <summary>[gun 0..8][state 0..4] = (joint count, first joint offset). See jointlist in ROBOT.H.</summary>
	public (short Count, short Offset)[,] AnimStates = new (short, short)[9, 5];

	static float Fix( ReadOnlySpan<byte> b, int at ) => BinaryPrimitives.ReadInt32LittleEndian( b[at..] ) / 65536f;

	internal static RobotInfo Read( byte[] file, int at )
	{
		var b = file.AsSpan( at, 486 );
		if ( BinaryPrimitives.ReadInt32LittleEndian( b[482..] ) != 0xABCD )
			throw new InvalidDataException( "robot_info sentinel mismatch; PIG layout is not the expected one." );

		var r = new RobotInfo
		{
			ModelNumber = BinaryPrimitives.ReadInt32LittleEndian( b ),
			GunCount = BinaryPrimitives.ReadInt32LittleEndian( b[4..] ),
			Explosion1VClip = BinaryPrimitives.ReadInt16LittleEndian( b[112..] ),
			Explosion1Sound = BinaryPrimitives.ReadInt16LittleEndian( b[114..] ),
			Explosion2VClip = BinaryPrimitives.ReadInt16LittleEndian( b[116..] ),
			Explosion2Sound = BinaryPrimitives.ReadInt16LittleEndian( b[118..] ),
			WeaponType = BinaryPrimitives.ReadInt16LittleEndian( b[120..] ),
			ContainsId = (sbyte)b[122],
			ContainsCount = (sbyte)b[123],
			ContainsProbability = (sbyte)b[124],
			ContainsType = (sbyte)b[125],
			ScoreValue = BinaryPrimitives.ReadInt32LittleEndian( b[126..] ),
			Lighting = Fix( b, 130 ),
			Strength = Fix( b, 134 ),
			Mass = Fix( b, 138 ),
			Drag = Fix( b, 142 ),
			CloakType = (sbyte)b[296],
			AttackType = (sbyte)b[297],
			BossFlag = (sbyte)b[298],
			SeeSound = b[299],
			AttackSound = b[300],
			ClawSound = b[301]
		};
		for ( int i = 0; i < 8; i++ )
		{
			r.GunPoints[i] = new( Fix( b, 8 + i * 12 ), Fix( b, 12 + i * 12 ), Fix( b, 16 + i * 12 ) );
			r.GunSubmodels[i] = b[104 + i];
		}
		for ( int i = 0; i < Difficulties; i++ )
		{
			r.FieldOfView[i] = Fix( b, 146 + i * 4 );
			r.FiringWait[i] = Fix( b, 166 + i * 4 );
			r.TurnTime[i] = Fix( b, 186 + i * 4 );
			r.FirePower[i] = Fix( b, 206 + i * 4 );
			r.Shield[i] = Fix( b, 226 + i * 4 );
			r.MaxSpeed[i] = Fix( b, 246 + i * 4 );
			r.CircleDistance[i] = Fix( b, 266 + i * 4 );
			r.RapidFireCount[i] = b[286 + i];
			r.EvadeSpeed[i] = b[291 + i];
		}
		for ( int gun = 0; gun < 9; gun++ )
			for ( int state = 0; state < 5; state++ )
			{
				int p = 302 + (gun * 5 + state) * 4;
				r.AnimStates[gun, state] = (BinaryPrimitives.ReadInt16LittleEndian( b[p..] ), BinaryPrimitives.ReadInt16LittleEndian( b[(p + 2)..] ));
			}
		return r;
	}
}
