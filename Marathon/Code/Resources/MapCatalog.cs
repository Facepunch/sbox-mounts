using Marathon.Game;

namespace Marathon;

/// <summary>
/// The colours of a map's light and air. The mount's own: the game works them out while it
/// runs, and nothing that sets them was found in the packages. Where the sun stands is the game's (<see cref="Game.MapLayout.Sun"/>).
/// </summary>
/// <param name="Sun">Also lights the sky.</param>
/// <param name="Shade">Light where no sun or lamp reaches.</param>
/// <param name="Far">What the distance fades to, fully by <paramref name="Clear"/> metres.</param>
/// <param name="Haze">Air that shows the sun's and the lamps' beams, <paramref name="Thickness"/> strong.</param>
/// <param name="Vivid">How strong colours are; 1 leaves them alone.</param>
/// <param name="Glow">How far bright lamps bleed.</param>
/// <param name="Lamps">How strong lamps are.</param>
/// <param name="Sky">The sky; without one, the engine's own clear one lit by the sun.</param>
internal sealed record MapLook( Color Sun, Color Shade, Color Far, float Clear, Color Haze, float Thickness, float Vivid = 1.12f, float Glow = 0.4f, MapSky Sky = null, float Lamps = 0.5f );

/// <summary>One of the game's places.</summary>
/// <param name="Id">File name in the map picker.</param>
/// <param name="Tag">Its map tag (class 8080A7BB), found by listing them all; Perimeter has eleven, of which this one holds everything.</param>
/// <param name="Spawns">Where players start: x, y and z in metres and a yaw. The mount's own choice.</param>
/// <param name="Sight">Pieces that aren't large are only there within this share of the distance the game gives them. The mount's own, for a
/// map of rooms: the game leaves out what is behind walls, which the mount can't.</param>
/// <param name="Picture">Its picture on the game's own zone screen, for the map picker. The game's data keeps them in one group for each
/// zone, without names.</param>
/// <param name="Look">Its light and air.</param>
/// <param name="Solid">How many metres around players, enemies and the camera everything is solid; the ground always is.</param>
internal sealed record MapKind( string Id, string Title, uint Tag, uint Picture, MapLook Look, Vector4[] Spawns, float Sight = 1, float Solid = 110 )
{
	public static readonly MapKind[] All =
	[
		new( "perimeter", "Perimeter", 0x80BB0693, 0x80A84D86, new( new( 3.8f, 3.75f, 3.55f ), new( 0.72f, 0.86f, 1.02f ), new( 0.34f, 0.47f, 0.55f ), 900, new( 0.6f, 0.8f, 0.95f ), 0.03f, 1.15f, 0.4f, Lamps: 0.9f, Sky: new( new( 0.07f, 0.13f, 0.19f ), new( 0.18f, 0.26f, 0.32f ), new( 0.45f, 0.5f, 0.5f ), 0.45f, 3,
			new SkyPlanet( 0x80A5EC12, new( 4149, 23847, 12942 ), 4450, new( 1.1f, 1.2f, 1.6f ), 0.2f ) ) ),
		[
			new( 333.5f, -107.4f, 24.3f, 158 ), new( 217.8f, -274.6f, 43.8f, 113 ), new( 236.3f, 223.2f, -22.4f, 180 ), new( 1.2f, 92.1f, 29.4f, 135 ),
			new( 136.9f, -309.7f, 25.4f, 68 ), new( -115.7f, -128.3f, 7.1f, 45 ), new( -120.7f, 137.4f, 15.7f, 180 ), new( -168.9f, 125.2f, 21.7f, 45 ),
			new( -44.8f, -3.3f, 6.9f, 225 ), new( -176.1f, -96.9f, 10.1f, 45 ), new( -160.4f, -217.3f, 9.8f, 248 ), new( 70.6f, -262.8f, 23.5f, 248 ),
			new( 321.1f, 189.3f, -13.6f, 158 ), new( 186.2f, 219.6f, -18.1f, 0 ), new( -105.2f, -180f, 10.3f, 293 ), new( 423.7f, 106.7f, -9.7f, 23 ),
		] ),
		new( "dire_marsh", "Dire Marsh", 0x80B6155B, 0x80A84D5C, new( new( 3f, 3f, 2.2f ), new( 0.46f, 0.58f, 0.56f ), new( 0.27f, 0.33f, 0.3f ), 500, new( 0.7f, 0.88f, 0.72f ), 0.02f, 1.18f, 0.4f, Lamps: 0.8f, Sky: new( new( 0.11f, 0.17f, 0.21f ), new( 0.28f, 0.35f, 0.31f ), new( 1.1f, 1.15f, 0.85f ), 0.5f, 2,
			new SkyPlanet( 0x80A5EC12, new( -25737, 7850, 9083 ), 2972, new( 0.95f, 0.5f, 1.3f ), 0.8f ),
			new SkyPlanet( 0x80A5EC14, new( -28616, -1428, 15194 ), 16600, new( 0.7f, 0.7f, 0.7f ), 0.15f ) ) ),
		[
			new( -224.5f, 24.1f, 23.8f, 315 ), new( 441.9f, 134.3f, 5.2f, 23 ), new( 225.9f, 122f, 16.4f, 135 ), new( 280.2f, 287.2f, 1.2f, 158 ),
			new( 377.6f, 53f, 14.6f, 338 ), new( -144.8f, -183f, 8.1f, 293 ), new( 125.3f, -36.3f, 17f, 113 ), new( -106.9f, 228.3f, 10.6f, 68 ),
			new( 452.7f, 41f, 14.6f, 135 ), new( 151f, 204.8f, 11.2f, 113 ), new( -179.9f, 168.1f, 8.3f, 203 ), new( 249.2f, 317.3f, 7.2f, 248 ),
			new( 353.8f, 200f, 1.8f, 248 ), new( -93.7f, -183.1f, 7.8f, 248 ), new( 131.3f, 89.9f, 16.1f, 248 ), new( 141.4f, 253.2f, 7.1f, 293 ),
		] ),
		new( "outpost", "Outpost", 0x80B04C30, 0x80A84D72, new( new( 0.4f, 0.52f, 0.8f ), new( 0.2f, 0.25f, 0.36f ), new( 0.095f, 0.125f, 0.175f ), 300, new( 0.52f, 0.7f, 0.9f ), 0.015f, 1.15f, 0.7f, Lamps: 1.1f, Sky: new( new( 0.115f, 0.175f, 0.205f ), new( 0.11f, 0.15f, 0.195f ), new( 0.08f, 0.1f, 0.11f ), 0.5f, 0,
			new SkyPlanet( 0x80BB339F, new( 37032, 7822, 5047 ), 6000, new( 0.1f, 0.12f, 0.16f ), 0.35f ) ) ),
		[
			new( 222.3f, 49f, -11.7f, 113 ), new( 76.3f, -37.1f, -4.6f, 293 ), new( 225.1f, 111.5f, -25.1f, 225 ), new( 196.9f, 11f, -21.7f, 0 ),
			new( 269.9f, 160.5f, -33.5f, 338 ), new( 129.5f, -23.6f, -23.7f, 248 ), new( 204.3f, -45.4f, -21.7f, 0 ), new( 161.3f, -152.5f, -30f, 0 ),
			new( 32.2f, 83.7f, -18.7f, 135 ), new( -7.6f, -54.9f, -27.9f, 113 ), new( 108.5f, 112.1f, -5.6f, 270 ), new( 270.8f, 57.6f, -29.6f, 23 ),
			new( 121f, -75.5f, -21.9f, 68 ), new( 278.1f, -125.8f, -29.6f, 225 ),
		], 0.5f ),
		new( "cryo_archive", "Cryo Archive", 0x80B2A7E5, 0x80ACC099, new( new( 1.4f, 1.5f, 2.3f ), new( 0.46f, 0.48f, 0.72f ), new( 0.34f, 0.35f, 0.64f ), 700, new( 0.65f, 0.65f, 1.0f ), 0.10f ),
		[
			new( -115.4f, -26.3f, 15.3f, 113 ), new( 147.7f, -109.3f, 11, 180 ), new( 140.5f, 52.2f, 11.3f, 293 ), new( 28.8f, -30.3f, 12, 135 ),
			new( -112.4f, 84.1f, 3.1f, 45 ), new( 64.2f, 70.4f, -5.9f, 68 ), new( 121.3f, -14, 15.3f, 90 ), new( 44.2f, 126.1f, -1.9f, 338 ),
			new( 6.2f, -190.3f, 27.8f, 180 ), new( -44.5f, 197.6f, -1.9f, 135 ), new( 81, 79.3f, -5.9f, 270 ), new( 11.3f, -61.6f, 2, 68 ),
			new( 44.7f, 101.1f, -5.8f, 90 ),
		], 0.5f, 70 ),
		new( "sanctuary", "Sanctuary", 0x80AACE1E, 0x80A84D45, new( new( 0.45f, 0.55f, 0.55f ), new( 0.62f, 0.73f, 0.80f ), new( 0.20f, 0.27f, 0.29f ), 1200, new( 0.80f, 0.85f, 0.95f ), 0.08f ),
		[
			new( -62.4f, -13.9f, 5.6f, 180 ), new( -151.7f, 55.0f, 5.6f, 45 ), new( -133.9f, 36.4f, 5.6f, 45 ), new( -63.0f, -29.3f, 5.6f, 0 ),
			new( -75.8f, 6.3f, 5.6f, 0 ), new( -32.4f, -29.4f, 5.6f, 135 ), new( -137.8f, 90.0f, 5.6f, 45 ), new( -151.3f, 74.9f, 5.6f, 45 ),
			new( -47.4f, -7.3f, 5.6f, 135 ), new( -157.9f, -38.8f, 0.1f, 315 ), new( -248.6f, -29.6f, 5.6f, 158 ), new( -138.8f, 105.0f, 5.6f, 45 ),
			new( -105.8f, -23.7f, 5.6f, 45 ), new( -179.2f, -29.0f, 5.6f, 248 ), new( -134.1f, 66.4f, 5.6f, 68 ), new( -33.0f, 1.3f, 5.6f, 180 ),
		] ),
	];

	public static MapKind Of( string id ) => All.FirstOrDefault( x => x.Id == id );
	public string Path => $"mount://marathon/maps/{Id}.scene";
}
