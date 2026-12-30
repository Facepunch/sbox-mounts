using Sandbox;
using Sandbox.Mounting;
using System.IO;
using System.Threading.Tasks;

namespace BlueCastle;

public sealed class DeadRising2Mount : GameMount
{
	public override string Title => "Dead Rising 2";
	public override string Ident => "dr2";
	public override long? SteamAppId => 45740;
}

public sealed class DeadRising3Mount : GameMount
{
	public override string Title => "Dead Rising 3";
	public override string Ident => "dr3";
	public override long? SteamAppId => 265550;
}

public abstract class GameMount : BaseGameMount
{
	internal BaseFileSystem Files { get; private set; }

	protected override void Initialize( InitializeContext context )
	{
		Files = context.GetFileSystem( SteamAppId.Value );
		IsInstalled = Files?.FileExists( BigArchive.Filename ) == true;
	}

	internal Stream Open() => Files.OpenRead( BigArchive.Filename );

	protected override Task Mount( MountContext context )
	{
		using var stream = Open();
		bool mounted = false;
		foreach ( var item in ItemCatalog.Read( stream, this is DeadRising3Mount ) )
		{
			// Texture names are local to the package, even for items sharing an atlas.
			foreach ( var pair in item.Surfaces )
			{
				string path = $"items/{item.Name}/{pair.Key}";
				context.Add( ResourceType.Texture, $"textures/{path}", new TextureLoader( pair.Key, pair.Value ) );
				context.Add( ResourceType.Material, $"materials/{path}", new MaterialLoader( path ) );
			}
			context.Add( ResourceType.Model, $"models/items/{item.Name}", new ModelLoader( item ) );
			mounted = true;
		}

		IsMounted = mounted;
		return Task.CompletedTask;
	}
}
