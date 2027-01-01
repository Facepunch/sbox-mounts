using IdTech3.Formats;

namespace IdTech3.jedi;

/// <summary>Mounts local Jedi Knight resources without extracting or redistributing game files.</summary>
public abstract partial class JediMount : IdTech3Mount
{
	protected override string BaseDirectory => "GameData/base";
	private string CollisionCookie => this is JediAcademyMount ? "JediAcademy.CollisionMode" : $"{Ident}.CollisionMode";
	private readonly object gate = new();
	private BaseFileSystem installation;
	private LayeredFileSystem fileSystem;
	private IEnumerable<string> FilePaths => fileSystem?.Files ?? Array.Empty<string>();

	public override GameProfile Profile { get; } = new()
	{
		LightShift = 1,
		ShaderDirectory = "shaders",
		EmptySkyColor = new( .58f, .67f, .78f )
	};
	public Md3CollisionMode CollisionMode { get; private set; } = Md3CollisionMode.ConvexHulls;
	public int IndexedFileCount
	{
		get
		{
			lock ( gate )
				return fileSystem?.Files.Count() ?? 0;
		}
	}

	protected override void Initialize( InitializeContext context )
	{
		CollisionMode = Game.Cookies?.Get<int>( CollisionCookie, 0 ) == 1 ? Md3CollisionMode.TriangleMesh : Md3CollisionMode.ConvexHulls;
		installation = context.GetFileSystem( AppId );
		IsInstalled = installation?.FileExists( BaseDirectory + "/assets1.pk3" ) == true;
	}
	protected override Task Mount( MountContext context )
	{
		lock ( gate )
		{
			Shutdown();
			if ( !IsInstalled )
				return Task.CompletedTask;
			try
			{
				var archives = OpenArchives( installation, BaseDirectory, strict: true ).ToArray();
				fileSystem = new LayeredFileSystem( "base", archives );
				RegisterAll( context );
				Log.Info( $"{Title}: {fileSystem.Files.Count()} files indexed from {archives.Length} PK3 archives." );
				return CompileShaderAndFinish();
			}
			catch { Shutdown(); throw; }
		}
	}
	public static string Normalize( string path ) => ZipSource.NormalizeRelativePath( path );
	public byte[] ReadFile( string path )
	{
		lock ( gate )
			return Normalize( path ) is { } key ? fileSystem?.Read( key ) : null;
	}
	public Task Refresh() => RefreshInternal();
	public async Task ConfigureCollision( Md3CollisionMode mode )
	{
		if ( !Enum.IsDefined( mode ) )
			throw new ArgumentOutOfRangeException( nameof( mode ) );
		CollisionMode = mode;
		Game.Cookies?.Set( CollisionCookie, (int)mode );
		if ( IsMounted )
			await Refresh();
		else
			await Sandbox.Mounting.Directory.Mount( Ident );
		Log.Info( $"{Title} collision: {mode}. Recreate existing colliders to use the new model physics." );
	}
	protected override void Shutdown()
	{
		lock ( gate )
		{
			base.Shutdown();
			fileSystem = null;
			materials.Clear();
			textures.Clear();
			shaderLibrary = null;
			skeletons.Clear();
			effects.Clear();
			effectSprites.Clear();
			nativeSprites.Clear();
			nativeLineMaterials.Clear();
			effectMaterials.Clear();
			effectDecals.Clear();
			weaponLoops.Clear();
			mapSoundSets = null;
			effectQuad = null;
			IsMounted = false;
		}
	}
}
