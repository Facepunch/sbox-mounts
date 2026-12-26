using System;
namespace Descent;

/// <summary>
/// A mounting implementation for Descent (1995). Reads the retail DESCENT.HOG / DESCENT.PIG
/// from the player's own Steam install at runtime; no game data is shipped with this mount.
/// </summary>
public partial class GameMount : BaseGameMount
{
	public override string Ident => "descent";
	public override string Title => "Descent";

	// Steam app 273570 = "Descent" (273580 = Descent 2). Verified against the Steam store API.
	const long AppId = 273570;
	public override long? SteamAppId => AppId;

	BaseFileSystem _fileSystem;

	/// <summary>The mounted instance, for runtime components (NPCs) that need the parsed PIG tables.</summary>
	internal static GameMount Current { get; private set; }

	internal PigFile Pig { get; private set; }
	HogFile _hog;
	string _hogPath, _pigPath;
	Lazy<(Color32[] Colors, byte[] Fade)> _palette;
	internal Color32[] Palette => _palette.Value.Colors;

	static bool ArchiveError( Exception e ) => e is IOException or InvalidDataException
		or UnauthorizedAccessException or ArgumentException or IndexOutOfRangeException;

	Stream OpenHog() => _fileSystem.OpenRead( _hogPath );

	byte[] ReadHogEntry( string name )
	{
		using var stream = OpenHog();
		return _hog.ReadBytes( stream, name );
	}

	(Color32[], byte[]) ReadPalette()
	{
		var raw = ReadHogEntry( "palette.256" );
		var colors = new Color32[256];
		for ( int i = 0; i < colors.Length; i++ )
			colors[i] = new( (byte)(raw[i * 3] * 255 / 63), (byte)(raw[i * 3 + 1] * 255 / 63), (byte)(raw[i * 3 + 2] * 255 / 63) );
		return (colors, MineLighting.Rows( raw ));
	}

	protected override void Initialize( InitializeContext context )
	{
		IsInstalled = false;
		_fileSystem = null;
		_hogPath = _pigPath = null;
		if ( !context.IsAppInstalled( AppId ) ) return;

		try
		{
			var fs = context.GetFileSystem( AppId );
			if ( fs is null ) return;

			// Pair archives from the same installation, including Steam's nested DOS folder.
			foreach ( var hogPath in fs.FindFile( "", "descent.hog", true ) )
			{
				string folder = hogPath[..^"descent.hog".Length];
				var pigName = fs.FindFile( folder, "descent.pig", false ).FirstOrDefault();
				if ( pigName is null ) continue;
				var pigPath = folder + pigName;
				using var hog = fs.OpenRead( hogPath );
				using var pig = fs.OpenRead( pigPath );
				if ( !HogFile.HasHeader( hog ) || !PigFile.HasDirectory( pig ) ) continue;
				_fileSystem = fs;
				_hogPath = hogPath;
				_pigPath = pigPath;
				IsInstalled = true;
				return;
			}
		}
		catch ( Exception e ) when ( ArchiveError( e ) )
		{
			Log.Warning( $"Cannot inspect the Descent installation: {e.Message}" );
		}
	}

	protected override void Shutdown()
	{
		AudioGeneration++;
		PendingPilot = null;
		_messages = null;
		_hog = null;
		_bossLoop = null;
		_fan = null;
		_sprites.Clear();
		_cloakMaterial = null;
		MorphParts.Clear();
		_robotMaterials.Clear();
		Cockpit?.Dispose();
		Cockpit = null;
		Array.Clear( SoundPaths );
		Pig = null;
		_palette = null;
		_mineFade = null;
		if ( Current == this ) Current = null;
	}

	/// <summary>Mount path of a PIG bitmap's texture, or its material when <paramref name="material"/> is set.</summary>
	internal string TexturePath( int bitmap, bool material = false )
		=> $"mount://{Ident}/{(material ? "materials" : "textures")}/{BitmapName( bitmap )}.{(material ? "vmat" : "vtex")}";

	string BitmapName( int bitmap ) => $"{bitmap:0000}_{Pig.Bitmaps[bitmap].Name.Replace( '#', '_' )}";

	/// <summary>
	/// Resolves a polymodel's local texture number to a PIG bitmap list index:
	/// ObjBitmaps[ObjBitmapPtrs[first_texture + n]] (POLYOBJ.C draw_polygon_model). Bitmap
	/// index 0 is the engine's bogus bitmap, so list index = value - 1.
	/// </summary>
	internal int ModelTexture( PigFile.PolyModel model, int local )
		=> Pig.ObjBitmaps[Pig.ObjBitmapPointers[model.FirstTexture + local]] - 1;

	protected override Task Mount( MountContext context )
	{
		Shutdown();

		try
		{
			if ( !IsInstalled ) throw new InvalidDataException( "Descent archives not found" );
			using var hogStream = OpenHog();
			_hog = HogFile.Read( hogStream );
			if ( !_hog.Entries.TryGetValue( "palette.256", out var palette ) || palette.Length != 768 + 34 * 256 )
				throw new InvalidDataException( "Missing or invalid palette.256" );

			var fs = _fileSystem;
			var path = _pigPath;
			Pig = PigFile.Read( () => fs.OpenRead( path ) );
			_palette = new( ReadPalette );
			_messages = new( ReadMineMessages );
			ReadLightDepth( _hogPath );
			RegisterLevels( context, _hog );
		}
		catch ( Exception e ) when ( ArchiveError( e ) )
		{
			Shutdown();
			context.AddError( $"Failed to read the Descent data files: {e.Message}" );
			return Task.CompletedTask;
		}

		for ( int i = 0; i < Pig.Bitmaps.Count; i++ )
		{
			context.Add( ResourceType.Texture, $"textures/{BitmapName( i )}", new TextureLoader( i ) );
			context.Add( ResourceType.Material, $"materials/{BitmapName( i )}", new MaterialLoader( i ) );
		}

		for ( int i = 0; i < 256; i++ )
			context.Add( ResourceType.Material, $"materials/flat{i}", new FlatMaterialLoader( i ) );

		for ( int i = 0; i < Pig.Sounds.Count; i++ )
		{
			var loader = new SoundLoader( i );
			context.Add( ResourceType.Sound, $"sounds/{i:000}_{Pig.Sounds[i].Name}", loader );
			SoundPaths[i] = loader.Path;
		}

		for ( int i = 0; i < Pig.Models.Count; i++ )
			context.Add( ResourceType.Model, $"models/model_{i:00}", new PolyModelLoader( i ) );

		for ( int i = 0; i < Pig.Robots.Count && i < 24; i++ )
		{
			var robot = Pig.Robots[i];
			if ( (uint)robot.ModelNumber >= Pig.Models.Count || (uint)robot.WeaponType >= Pig.Weapons.Length ) continue;
			var model = Pig.Models[robot.ModelNumber];
			for ( int part = 0; part < model.SubmodelCount; part++ )
				context.Add( ResourceType.Model, $"parts/{robot.ModelNumber}_{part}", new PolyModelLoader( robot.ModelNumber, part ) );
			var loader = new RobotLoader( i );
			loader.Tags.Add( "npc" );
			context.Add( ResourceType.PrefabFile, $"npc/robot_{i:00}.prefab", loader );
		}

		RegisterPyro( context );
		Current = this;
		IsMounted = true;
		return Task.CompletedTask;
	}
}
