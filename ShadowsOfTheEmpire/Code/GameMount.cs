using Sandbox;
using Sandbox.Mounting;
using System;
using System.IO;
using System.Threading.Tasks;

namespace ShadowsOfTheEmpire;

public sealed partial class GameMount : BaseGameMount
{
	public override string Ident => "sote";
	public override string Title => "Shadows of the Empire";
	public override long? SteamAppId => 560170;

	const string SwitchFile = "Sdata/SWITCH01.WAV";
	BaseFileSystem files;
	internal bool HasWeapons { get; private set; }
	BossHud.Glyph[] pickupFont;
	internal BossHud.Glyph[] PickupFont()
	{
		if ( pickupFont != null ) return pickupFont;
		using var file = OpenData( "Shadows.exe" );
		return pickupFont = BossHud.ReadFonts( file, PickupFeedback.Alphabet, 0 );
	}
	VehicleHud instruments;
	internal VehicleHud Instruments()
	{
		if ( instruments != null ) return instruments;
		using var file = OpenData( "Shadows.exe" );
		return instruments = new VehicleHud( file );
	}
	protected override void Shutdown()
	{
		Array.Clear( npcSounds );
		Array.Clear( missionArt );
		pickupFont = null;
		HasWeapons = false;
		instruments = null;
		base.Shutdown();
	}

	protected override void Initialize( InitializeContext context )
	{
		files = context.GetFileSystem( SteamAppId.Value );
		IsInstalled = HasFiles( files );
	}

	static bool HasFiles( BaseFileSystem fs ) =>
		fs is not null && fs.FileExists( "Sdata/Shadows.exe" ) && fs.FileExists( SwitchFile );

	internal Stream OpenData( string file ) => files.OpenRead( "Sdata/" + file );

	protected override Task Mount( MountContext context )
	{
		if ( !HasFiles( files ) )
		{
			context.AddError( "Missing Sdata/Shadows.exe or " + SwitchFile );
			return Task.CompletedTask;
		}

		try
		{
			using ( var exe = OpenData( "Shadows.exe" ) ) PcPictures.ValidateLayout( exe );
			RegisterAudio( context );
			PickupBank.Register( context, files );
			bool jetpack = files.FileExists( "Sdata/DATA14.DLL" );
			if ( jetpack ) JetBank.Register( context );
			else Log.Warning( "Missing Sdata/DATA14.DLL. Jetpack, Gall, Sewer and Palace are unavailable." );
			HasWeapons = files.FileExists( "Sdata/DATA04.DLL" );
			if ( !HasWeapons ) Log.Warning( "Missing Sdata/DATA04.DLL. Default blaster and weapon bank unavailable." );
			RegisterGroundLevels( context, jetpack );
			RegisterVehiclesAndMissions( context );
			RegisterCombatAndEcho( context );
			IsMounted = true;
		}
		catch ( Exception e ) when ( e is IOException or InvalidDataException or UnauthorizedAccessException )
		{
			context.AddError( $"Sdata: {e.Message}" );
		}

		return Task.CompletedTask;
	}

	void RegisterGroundLevels( MountContext context, bool jetpack )
	{
		if ( files.FileExists( "Sdata/DATA08.DLL" ) )
			context.Add( ResourceType.Scene, "maps/ord_mantell_train", new TrainLevel() );
		if ( files.FileExists( "Sdata/DATA10.DLL" ) )
			context.Add( ResourceType.Scene, "maps/ord_mantell_junk", new JunkLevel() );
		foreach ( var (number, path, title) in FootLevel.Sections() )
			if ( (number < 25 || jetpack) && files.FileExists( $"Sdata/DATA{number:D2}.DLL" ) )
				context.Add( ResourceType.Scene, $"maps/{path}", new FootLevel( number, title, campaign: number is 25 or 26 or 27 ) );
		if ( files.FileExists( "Sdata/DATA20.DLL" ) )
			context.Add( ResourceType.Scene, "maps/space_freighter_a_campaign", new FootLevel( 20, "9a. Space Freighter", campaign: true ) );
		if ( files.FileExists( "Sdata/DATA21.DLL" ) )
			context.Add( ResourceType.Scene, "maps/space_freighter_b_campaign", new FootLevel( 21, "9b. Space Freighter", campaign: true ) );
		if ( files.FileExists( "Sdata/DATA22.DLL" ) )
			context.Add( ResourceType.Scene, "maps/space_freighter_c_campaign", new FootLevel( 22, "9c. Space Freighter", campaign: true ) );
		// Gall starts with the jetpack and transfers to the second cliff section.
		if ( jetpack && files.FileExists( "Sdata/DATA15.DLL" ) )
		{
			context.Add( ResourceType.Scene, "maps/gall_cliff_base_b_combat", new EchoBase( 15, true ) );
			context.Add( ResourceType.Scene, "maps/gall_campaign", new EchoBase( 14, true, true ) );
		}
	}

	void RegisterVehiclesAndMissions( MountContext context )
	{
		if ( files.FileExists( "Sdata/DATA30.DLL" ) )
		{
			context.Add( ResourceType.Model, OutriderAssets.NameBase, new OutriderAssets() );
			TieBank.Register( context );
			StarDestroyerBank.Register( context );
			context.Add( ResourceType.Scene, "maps/skyhook_campaign", new SkyLevel( 30 ) );
			if ( files.FileExists( "Sdata/DATA29.DLL" ) )
				context.Add( ResourceType.Scene, "maps/station_chase_campaign", new SkyLevel( 29 ) );
		}
		if ( files.FileExists( "Sdata/DATA17.DLL" ) )
		{
			MenuActorBank.Register( context, 17, "swoop_gang", "Swoop Gang Rider" );
			context.Add( ResourceType.Model, SwoopAssets.NameBase, new SwoopAssets() );
			context.Add( ResourceType.Scene, "maps/swoop_campaign", new RaceLevel() );
		}
		if ( files.FileExists( "Sdata/DATA03.DLL" ) )
		{
			context.Add( ResourceType.Scene, "maps/hoth_campaign", new HothLevel() );
			HothNpc.Register( context );
			ProbeBank.Register( context );
			context.Add( ResourceType.Model, SpeederAssets.NameBase, new SpeederAssets() );
		}
	}

	void RegisterCombatAndEcho( MountContext context )
	{
		if ( HasWeapons )
		{
			TroopBank.Register( context );
			if ( files.FileExists( "Sdata/DATA10.DLL" ) ) MenuActorBank.Register( context, 10, "ig88", "IG-88" );
			if ( files.FileExists( "Sdata/DATA27.DLL" ) ) MenuActorBank.Register( context, 27, "gladiator_droid", "Gladiator Droid" );
			if ( files.FileExists( "Sdata/DATA22.DLL" ) ) TroopBank.RegisterImperials( context );
			if ( files.FileExists( "Sdata/DATA26.DLL" ) ) TroopBank.RegisterPalace( context );
			TripodBank.Register( context );
			WeaponBank.Register( context );
		}
		if ( files.FileExists( "Sdata/DATA15.DLL" ) )
		{
			if ( !files.FileExists( "Sdata/DATA05.DLL" ) ) TroopBank.RegisterWalker( context, 15 );
			GallBank.Register( context );
		}
		if ( files.FileExists( "Sdata/DATA05.DLL" ) )
		{
			TroopBank.RegisterWalker( context, 5 );
			context.Add( ResourceType.Scene, "maps/echo_base_b_combat", new EchoBase( 5, true ) );
			if ( HasWeapons )
				context.Add( ResourceType.Scene, "maps/echo_campaign", new EchoBase( 4, true, true ) );
		}
	}
}
