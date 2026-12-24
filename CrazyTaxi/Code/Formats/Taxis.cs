namespace CrazyTaxi.Formats;

/// <summary>
/// The drivers' taxis, and the bike, put together as the game draws them standing still: body, lights and wheels
/// (FUN_00517D70, the bike FUN_00517370) and the driver at the wheel (FUN_004C4FC0).
/// </summary>
sealed class Taxis( GameExe exe, Figures figures )
{
	public static readonly string[] Names = ["axel", "bd_joe", "gena", "gus", "bike"];
	const int Bike = 4;
	public static bool IsBike( int taxi ) => taxi == Bike;
	/// <summary>Where its driver's parts start: after the body and four wheels, or the bike, two wheels and the pedals.</summary>
	public const int Driver = 7;
	/// <summary>How many of its parts, the first ones, are its body.</summary>
	public static int Bodies( int taxi ) => taxi == Bike ? 2 : 3;

	/// <summary>Where a driver sits: 4.36 to the left, each with their own height and distance from the middle.</summary>
	static readonly Vector3[] Seats = [new( 4.36f, 0, -1.012f ), new( 4.36f, 0, -0.122f ), new( 4.36f, 0, -1.672f ), new( 4.36f, 1.21f, 0.728f ), default];
	/// <summary>The driver's hands on the wheel (a keyed movement of two frames).</summary>
	const uint Driving = 0x0C8E2204;
	/// <summary>The bike's crank and its two pedals.</summary>
	static readonly (uint Model, Vector3 At)[] Pedals = [(0x0C3BFFE0, new( 0, 3.5f, 3.26f )), (0x0C3C05A8, new( 2.3f, 1.2f, 3.26f )), (0x0C3C07C8, new( -2.3f, 5.8f, 3.26f ))];

	/// <summary>The models of a taxi and where each goes. It looks along +Z.</summary>
	public List<(uint Model, Figures.Pose Pose)> Parts( int taxi )
	{
		// Its models, then the front and the back wheels' places
		uint Model( uint k ) => exe.ReadU32( exe.ReadU32( 0x013E9214 + (uint)(4 * taxi) ) + 4 * k );
		Vector3 Wheel( uint k ) => exe.ReadVector( exe.ReadU32( 0x013EA870 + (uint)(4 * taxi) ) + 12 * k );
		var parts = new List<(uint, Figures.Pose)>();
		void Add( uint model, Vector3 at ) => parts.Add( (model, Figures.Pose.Place( at )) );

		const float WheelsAt = -0.7f;
		if ( taxi == Bike )
		{
			var body = new Vector3( 0, -1.2f, 0 );
			Add( Model( 4 ), body );
			Add( Model( 6 ), body );
			Add( Model( 0 ), new Vector3( 0, WheelsAt, Wheel( 0 ).z ) );
			Add( Model( 3 ), new Vector3( 0, WheelsAt, Wheel( 3 ).z ) );
			foreach ( var (model, at) in Pedals ) parts.Add( (model, Figures.Pose.TurnY( MathF.PI ).On( Figures.Pose.Place( at ) )) );
		}
		else
		{
			// Body, what's on it, and the lights when it isn't braking
			var body = new Vector3( 0, -2.3f, 0 );
			foreach ( uint k in new uint[] { 4, 5, 8 } ) Add( Model( k ), body );
			for ( uint k = 0; k < 4; k++ ) Add( Model( k ), Wheel( k ).WithY( WheelsAt ) );
		}

		var pose = figures.Keyed( Driving, 0 );
		var seat = Figures.Pose.TurnY( MathF.PI ).On( Figures.Pose.Place( Seats[taxi] ) );
		foreach ( var (joint, model) in figures.Parts( taxi % 4 + 1 ) ) parts.Add( (model, pose[joint].On( seat )) );
		return parts;
	}
}
