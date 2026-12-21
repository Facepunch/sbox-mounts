namespace Quake;

internal sealed class BrushModel( string game, string file ) : ResourceLoader<GameMount>
{
	protected override object Load()
	{
		var bsp = Host.ReadBsp( game, file );
		return new BrushGeometry( Host, game, file, false, 64 ).BuildWorldModel( bsp, resourcePath: Path );
	}
}
