using System;
using System.Linq;

namespace Prey.Maps;

using Vector3 = System.Numerics.Vector3;
using Matrix4x4 = System.Numerics.Matrix4x4;

/// <summary>
/// The areas of Talos I, each one of the game's levels, and where on the station they are. Every level has a space of its
/// own. How they go together follows from what neighbours have in common: rooms that both have a copy of, or else the
/// doors between them. The game never has two of them at once, and in places they'd run into each other by some metres.
/// Those are moved apart by the least that it takes.
/// </summary>
/// <param name="Id">What the map goes by.</param>
/// <param name="Level">The level's folder.</param>
/// <param name="Start">Which of the places to start from is the one for players.</param>
/// <param name="Turn">How far it's turned on the station, in degrees.</param>
/// <param name="Move">Where its own middle is on the station after that, in metres.</param>
internal sealed record StationArea( string Id, string Title, string Level, string Start, float Turn, Vector3 Move )
{
	public string Archive => $"GameSDK/Levels/Campaign/{Level}/level.pak";

	public Matrix4x4 OnStation => Matrix4x4.CreateRotationZ( Turn * MathF.PI / 180 ) * Matrix4x4.CreateTranslation( Move );

	public const string Exterior = "exterior";

	/// <summary>What stands for it where several areas are told in one number.</summary>
	public int Bit => 1 << Array.IndexOf( All, this );

	/// <summary>Whether it has no windows at all, so that there can't be stars where one of its walls ends.</summary>
	public bool Closed => Id is "neuromod" or "psychotronics" or "lifesupport";

	/// <summary>About the middle of the station, which is where the map of all of it has its own.</summary>
	public static readonly Vector3 Middle = new( 700, 700, 800 );

	public static readonly StationArea[] All =
	{
		new( "lobby", "Talos I Lobby", "Research/Lobby", "SpawnPoint6", 0, new( 380.9f, 23.6f, 332.1f ) ),
		new( "neuromod", "Neuromod Division", "Research/SimulationLabs", "SpawnPoint5", 45, new( 1383.22f, -924.54f, 811.3f ) ),
		new( "psychotronics", "Psychotronics", "Research/Psychotronics", "SpawnPoint4", 90, new( 1765.89f, -464.18f, 560.66f ) ),
		new( "shuttlebay", "Shuttle Bay", "Research/ShuttleBay", "SpawnPoint3", 0, new( -260.4f, -674.9f, 686.8f ) ),
		new( "hardware", "Hardware Labs", "Research/Prototype", "SpawnPoint1", 0, new( 112.69f, 256.73f, 266.65f ) ),
		new( "guts", "G.U.T.S.", "Research/ZeroG_UtilityTunnels", "SpawnPoint5", 0, new( 515f, 217f, 181f ) ),
		new( "arboretum", "Arboretum", "Executive/Arboretum", "SpawnFromLobby", 0, new( -975.75f, 294.94f, 1168.09f ) ),
		new( "bridge", "Bridge", "Executive/Bridge", "SpawnPoint1", 0, new( -301.19f, 577.04f, 916.69f ) ),
		new( "deepstorage", "Deep Storage", "Executive/CorporateIT", "switch", 180, new( 2055.43f, 1454.78f, 894.51f ) ),
		new( "crew", "Crew Quarters", "Executive/CrewFacilities", "SpawnPoint1", 0, new( -573.62f, -276.91f, 900.65f ) ),
		new( "cargobay", "Cargo Bay", "Engineering/CargoBay", "SpawnPoint3", 0, new( 550.25f, 637f, -16.5f ) ),
		new( "lifesupport", "Life Support", "Engineering/LifeSupport", "SpawnPoint6", 90, new( 980f, 679f, 549f ) ),
		new( "powerplant", "Power Plant", "Engineering/PowerSource", "SpawnPoint1", 0, new( 96.2f, -511.25f, 468.9f ) ),
		new( "exterior", "Talos I Exterior", "Station/Exterior", "SpawnFromShuttle", 0, Vector3.Zero ),
	};

	public static StationArea Find( string id ) => All.FirstOrDefault( x => x.Id == id );
}
