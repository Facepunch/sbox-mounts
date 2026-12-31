namespace UnrealEngine5;

public abstract partial class GameMount : BaseGameMount
{
	protected abstract string Archive { get; }
	protected abstract string Project { get; }

	BaseFileSystem files;
	internal PakFile Pak { get; private set; }

	// Optional shared content referenced by game packages, outside /Game.
	internal virtual string SharedPackage( string path, string type ) => null;

	internal abstract Material CreateMaterial( string path, MaterialData data );

	protected override void Initialize( InitializeContext context )
	{
		files = SteamAppId is long id ? context.GetFileSystem( id ) : null;
		IsInstalled = files?.FileExists( Archive ) == true;
	}

	protected override Task Mount( MountContext context )
	{
		Pak = new PakFile( files.OpenRead( Archive ) );
		var directory = Pak.ReadDirectory( Project );
		var registry = new AssetRegistry( Pak.Read( directory.Files[Project + "/AssetRegistry.bin"] ) );
		RegisterPackages( context, directory, registry );

		IsMounted = true;
		return Task.CompletedTask;
	}
}
