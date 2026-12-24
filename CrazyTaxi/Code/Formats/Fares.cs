namespace CrazyTaxi.Formats;

/// <summary>The people who want a taxi: where they wait, who they are, how they move and where they may want to go (FUN_004FDD90).</summary>
static class Fares
{
	/// <summary>A fare: the figure, where they stand, and three destinations (-1: they don't want one).</summary>
	public readonly record struct Fare( int Figure, Vector3 At, int[] To );

	/// <summary>By challenge, 3 to 14: the first record and how many (the switch of FUN_004FDD90).</summary>
	static readonly (uint At, uint Count)[] Challenges =
	{
		(0x013C3888, 1), (0x013C31F8, 1), (0x013C3220, 1), (0x013C3248, 1), (0x013C3270, 1), (0x013C3298, 10),
		(0x013C3428, 3), (0x013C34A0, 8), (0x013C35E0, 7), (0x013C36F8, 1), (0x013C3720, 1), (0x013C3748, 7),
	};

	public static List<Fare> Read( GameExe exe, int stage, int challenge )
	{
		var (at, count) = stage == 1 ? (0x013B9F18u, 246u) : stage == 2 ? (0x013BE518u, 246u) : challenge is >= 3 and <= 14 ? Challenges[challenge - 3] : (0u, 0u);
		var list = new List<Fare>();
		for ( uint i = 0; i < count; i++ )
		{
			uint o = at + 0x28 * i;
			list.Add( new Fare( (int)exe.ReadU32( 0x0058A4B8 + 4 * exe.ReadU32( o + 4 ) ), exe.ReadVector( o + 8 ),
				Enumerable.Range( 0, 3 ).Select( k => (int)(sbyte)exe.ReadU8( o + 0x18 + (uint)k ) ).ToArray() ) );
		}
		return list;
	}

	/// <summary>One flat model of them, from far off.</summary>
	public static uint Flat( GameExe exe, int figure ) => exe.ReadU32( 0x013552B4 + (uint)(4 * figure) );

	/// <summary>Those that stand about the women's way (FUN_004B5FF0).</summary>
	static bool Second( int figure ) => figure is 24 or 26 or 31 or 32 or 33 or 35 or 36 or 38 or 41 or 42 or 44 or 46 or 48 or 49 or 51 or 52 or 55 or 57;

	static readonly uint[] StandingFirst = [0x0CAEC25C, 0x0CAEC580, 0x0CAF081C, 0x0CAF4AB8, 0x0CAF04F8, 0x0CAF4794],
		StandingSecond = [0x0CADB018, 0x0CADB33C, 0x0CADB660, 0x0CADB984, 0x0CADBCA8, 0x0CAE3244, 0x0CAE3568, 0x0CAE388C, 0x0CAE7FC0, 0x0CAEBF38],
		Looking = [0x0CB03914, 0x0CB24F2C, 0x0CB0F5F0, 0x0CB0F914, 0x0CB0FC38, 0x0CB17990, 0x0CB25250],
		Hailing = [0x0CB095F0, 0x0CB0F2CC, 0x0CB1D66C, 0x0CB24C08, 0x0CB2C030],
		CloseBy = [0x0CAD674C, 0x0CADACF4, 0x0CA80184];

	/// <summary>
	/// The movements to choose from: standing about, looking out for a taxi (within 750), hailing it (500), and when it's there
	/// (150). FUN_004B0550 and FUN_004B16E0. Those who don't want one only stand about.
	/// </summary>
	public static uint[] Movements( int figure, bool wants, int stage ) => !wants || stage == 0 ? Second( figure ) ? StandingSecond : StandingFirst
		: stage == 1 ? Looking : stage == 2 ? Hailing : CloseBy;

	/// <summary>In Crazy Box's 3-1 the ones at the start want a taxi, the ones out there wait for them (they face them).</summary>
	public static bool Waits( int figure ) => figure is 26 or 33 or 32 or 52 or 38;
}
