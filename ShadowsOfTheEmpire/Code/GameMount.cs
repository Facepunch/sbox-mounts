using Sandbox;
using Sandbox.Mounting;
using System;
using System.IO;
using System.Buffers.Binary;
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
			using var source = files.OpenRead( SwitchFile );
			CheckHeader( source, 9132, 11025 );
			context.Add( ResourceType.Sound, "sounds/switch01", new WaveLoader( "SWITCH01", 9132, 11025, false ) );
			foreach ( var (sound, size) in new (string, int)[] {
				("conveyer",44446), ("crunch3",43820), ("dr-wlk-1",25452), ("droiddn4",50780),
				("droidup3",26588), ("garddeth",41452), ("ig88tlk1",33836), ("trprfall4",24582),
				("tie_by1",36392), ("ti_ls04",26236),
				("outgun1",22188), ("falcoff",50604), ("ex-smal1",47372), ("bikelp2",93672), ("bikeaccel1",101786), ("crunch2",15916), ("beeps",10894), ("bikehit2",11820), ("speeder",79738), ("trainlp",56820), ("spdrgun2",12194), ("proton1",31240), ("lever1",9228), ("target_4",8326),
				("ex-tiny1",23386), ("ex-lrg1",62216), ("crunch1",28268),
				("v-blast",11026), ("v-hey",7932), ("v-hey2",8236), ("v-stop",7708), ("v-there",13276), ("v-you",10348),
				("wlkbst03",54326), ("atat_2",194530), ("atst_2",91668), ("door",41836), ("latch1",19890), ("pistol3",9880),
				("repeater",14584), ("ilb14",110636), ("ilb15",80428), ("ilb16",64300), ("ilb17",210732), ("ilb18",139324), ("ilb21",114104),
				("falclp2",104800), ("falcfly",42604), ("seeking",22138), ("flmthrw2",10076),
				("disruptr",34460), ("chime4",8176), ("seekpu",6508), ("invuln",28936), ("stunpu",15980), ("ex-med1",47916), ("probalrm",27080), ("probe-1",27312), ("probfir3",14262), ("droiddn2",31740), ("trprdie1",15716), ("trprdie2",5118),
				("trprdie4",14956), ("wamproar",44012), ("gardroar",27948),
				("ilb46",145068), ("ilu13",121772), ("ilu16",116524), ("ilu17",169260), ("ilu19",35628), ("ilu20",185132),
				("ilb24",118700), ("ilb26",87084), ("ilb27",153516), ("ilb29",133420),
				("badbike",93672), ("trbolasr",100246), ("trprscrm4",9836), ("death2",150520), ("beamlp1",51022), ("rumble1",72440), ("stone_loop",43530),
				("creatatk",28934), ("creatdie",25040), ("creatlrk",19348), ("sewer2",32836), ("splash-3",43116),
				("dr-hov-3",9692), ("dr-hyd-1",8620), ("gardstik",5784),
				("droidup1",9452), ("elev2-2",9722),
				("ilb37",177964), ("ilb38",155820), ("ilb39",70700), ("ilb40",107436), ("ilb41",100140),
				("ilb42",243628), ("ilb43",227372), ("ilb44",196652) } )
			{
				if ( !files.FileExists( $"Sdata/{sound}.wav" ) ) continue;
				try
				{
					using var effect = OpenData( $"{sound}.wav" );
					int rate = sound.StartsWith( "ilb" ) || sound.StartsWith( "ilu" ) ||
						sound is "trbolasr" or "badbike" or "bikelp2" or "bikeaccel1" or "trainlp" or "speeder" or "ex-tiny1" or "ex-lrg1" or "wlkbst03" or "atst_2" or "atat_2" or "ex-med1" or "ex-smal1" ? 22050 : 11025;
					CheckHeader( effect, size, rate );
					if ( sound == "rumble1" ) context.Add( ResourceType.Sound, "sounds/destroyer_rumble", new WaveLoader( sound, size, rate, true ) );
					if ( sound == "atat_2" ) context.Add( ResourceType.Sound, "sounds/atat_2_once", new WaveLoader( sound, size, rate, false ) );
					// The pistol requests a loop. NPC one-shots still use the original path.
					if ( sound == "repeater" ) context.Add( ResourceType.Sound, "sounds/repeater_loop", new WaveLoader( sound, size, rate, true ) );
					context.Add( ResourceType.Sound, $"sounds/{sound}", new WaveLoader( sound, size, rate, sound is "sewer2" or "badbike" or "tie_by1" or "bikelp2" or "trainlp" or "speeder" or "atat_2" or "seeking" or "falcfly" or "falclp2" or "probe-1" ) );
				}
				catch ( Exception e ) when ( e is IOException or InvalidDataException or UnauthorizedAccessException )
				{
					context.AddError( $"{sound}: {e.Message}" );
				}
			}
			foreach ( var (track, size) in new[] { ("04",1678354), ("05",1301280), ("08",3191816), ("09",3779981), ("14",2660714), ("07",3134852), ("10",2290867), ("11",2523015), ("12",2598502), ("13",3953720) } )
			{
				string file = $"MUSIC/Track{track}.ogg";
				if ( files.FileExists( $"Sdata/{file}" ) )
					context.Add( ResourceType.Sound, $"music/track{track}", new MusicLoader( file, size ) );
			}
			PickupBank.Register( context, files );
			bool jetpack = files.FileExists( "Sdata/DATA14.DLL" );
			if ( jetpack ) JetBank.Register( context );
			else Log.Warning( "Missing Sdata/DATA14.DLL. Jetpack, Gall, Sewer and Palace are unavailable." );
			HasWeapons = files.FileExists( "Sdata/DATA04.DLL" );
			if ( !HasWeapons ) Log.Warning( "Missing Sdata/DATA04.DLL. Default blaster and weapon bank unavailable." );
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
			// Echo and Gall B are live campaign destinations.
			if ( jetpack && files.FileExists( "Sdata/DATA15.DLL" ) )
			{
				context.Add( ResourceType.Scene, "maps/gall_cliff_base_b_combat", new EchoBase( 15, true ) );
				context.Add( ResourceType.Scene, "maps/gall_campaign", new EchoBase( 14, true, true ) );
			}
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
				context.Add( ResourceType.Scene, "maps/speeder_lab", new SpeederLab() );
			}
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
			IsMounted = true;
		}
		catch ( Exception e ) when ( e is IOException or InvalidDataException or UnauthorizedAccessException )
		{
			context.AddError( $"Sdata: {e.Message}" );
		}

		return Task.CompletedTask;
	}

	static byte[] ReadSwitch( Stream source ) => ReadEffect( source, 9132 );

	// Validate required files and RIFF metadata at registration. Resource
	// loaders retain only the descriptor and revalidate on actual use.
	static void CheckHeader( Stream source, int size, int rate )
	{
		if ( source.Length != size ) throw new InvalidDataException( "Unexpected sound size" );
		Span<byte> bytes = stackalloc byte[56];
		source.ReadExactly( bytes );
		NormalizeHeader( bytes, size, rate );
	}

	static byte[] ReadEffect( Stream source, int size, int rate = 11025 )
	{
		if ( source.Length != size ) throw new InvalidDataException( "Unexpected sound size" );
		var wave = new byte[size];
		source.ReadExactly( wave );
		int length = NormalizeHeader( wave, size, rate );
		if ( length != size ) Array.Resize( ref wave, length );
		return wave;
	}

	static int NormalizeHeader( Span<byte> wave, int size, int rate )
	{
		// ATST_2 and ATAT_2 have a WAVEFORMATEX block with a zero-length extension.
		int extra = size is 91668 or 194530 ? 2 : 0;
		// ILB21 includes a valid mono PCM fact chunk between fmt and data.
		if ( size == 114104 )
		{
			if ( BinaryPrimitives.ReadUInt32LittleEndian( wave.Slice( 4 ) ) != size - 8 ||
				!wave.Slice( 36, 4 ).SequenceEqual( "fact"u8 ) ||
				BinaryPrimitives.ReadUInt32LittleEndian( wave.Slice( 40 ) ) != 4 ||
				BinaryPrimitives.ReadUInt32LittleEndian( wave.Slice( 44 ) ) != (size - 56) / 2 )
				throw new InvalidDataException( "Invalid ILB21 frame count" );
			wave.Slice( 48 ).CopyTo( wave.Slice( 36 ) );
			size -= 12;
			BinaryPrimitives.WriteUInt32LittleEndian( wave.Slice( 4 ), (uint)(size - 8) );
		}
		var header = wave.Slice( 0, 44 + extra );
		// Some retail files overstate RIFF length by 12. The data chunk ends at EOF.
		if ( size is 169260 or 185132 or 100246 or 153516 or 133420 or 196652 or 62216 or 54326 or 91668 or 194530 or 79738 && BinaryPrimitives.ReadUInt32LittleEndian( header[4..] ) == size + 4 )
			BinaryPrimitives.WriteUInt32LittleEndian( header[4..], (uint)(size - 8) );
		if ( !header.StartsWith( "RIFF"u8 ) || !header[8..].StartsWith( "WAVEfmt "u8 ) ||
			extra != 0 && BinaryPrimitives.ReadUInt16LittleEndian( header[36..] ) != 0 ||
			!header[(36 + extra)..].StartsWith( "data"u8 ) ||
			BinaryPrimitives.ReadUInt32LittleEndian( header[4..] ) != size - 8 ||
			BinaryPrimitives.ReadUInt32LittleEndian( header[16..] ) != 16 + extra ||
			BinaryPrimitives.ReadUInt32LittleEndian( header[(40 + extra)..] ) != size - 44 - extra )
			throw new InvalidDataException( "Invalid PCM WAV chunks" );

		if ( BinaryPrimitives.ReadUInt16LittleEndian( header[20..] ) != 1 ||
			BinaryPrimitives.ReadUInt16LittleEndian( header[22..] ) != 1 ||
			BinaryPrimitives.ReadUInt32LittleEndian( header[24..] ) != rate ||
			BinaryPrimitives.ReadUInt32LittleEndian( header[28..] ) != rate * 2 ||
			BinaryPrimitives.ReadUInt16LittleEndian( header[32..] ) != 2 ||
			BinaryPrimitives.ReadUInt16LittleEndian( header[34..] ) != 16 )
			throw new InvalidDataException( "Expected mono PCM16 at expected rate" );

		return size;
	}

	sealed class WaveLoader( string sound, int size, int rate, bool loop ) : ResourceLoader<GameMount>
	{
		protected override object Load()
		{
			if ( IsShutdown ) return null;
			using var stream = Host.OpenData( $"{sound}.wav" );
			var samples = sound == "SWITCH01" ? ReadSwitch( stream ) : ReadEffect( stream, size, rate );
			return SoundFile.FromWav( Path, samples, new SoundFile.LoadOptions { Loop = loop } );
		}
	}

	sealed class MusicLoader( string file, int size ) : ResourceLoader<GameMount>
	{
		protected override object Load()
		{
			if ( IsShutdown ) return null;
			using var stream = Host.OpenData( file );
			if ( stream.Length != size ) return null;
			var bytes = new byte[size];
			stream.ReadExactly( bytes );
			if ( !bytes.AsSpan().StartsWith( "OggS"u8 ) ) return null;
			return SoundFile.FromOgg( Path, bytes, new SoundFile.LoadOptions { Loop = true } );
		}
	}

}
