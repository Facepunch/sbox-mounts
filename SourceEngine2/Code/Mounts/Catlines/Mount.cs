using SourceEngine2;

namespace Catlines;

public sealed class Mount : GameMount
{
	public override string Ident => "catlines";
	public override string Title => "CATLINES";
	public override long? SteamAppId => 5300870;
	protected override string ContentPath => "assets";

	protected override string ResolveShader( string shader ) => shader;

	protected override string FindDependency( string path ) => base.FindDependency( path ) ?? path;
}
