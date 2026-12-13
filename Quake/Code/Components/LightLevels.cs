namespace Quake;

[Hide]
public sealed class LightLevels : Component
{
	private readonly byte[] levels = new byte[32];
	private Texture texture;
	internal int Revision { get; private set; }
	internal uint Mask { get; private set; }
	internal float Weight( int index ) => levels[index] / 12f;

	internal void Set( int index, int level )
	{
		if ( Application.IsDedicatedServer ) return;
		uint bit = 1u << index;
		if ( level < 0 && (Mask & bit) == 0 ) return;
		if ( level >= 0 && (Mask & bit) != 0 && levels[index] == level ) return;
		if ( level < 0 ) Mask &= ~bit;
		else
		{
			levels[index] = (byte)level;
			Mask |= bit;
			if ( texture is null )
			{
				texture = Texture.Create( 32, 1, ImageFormat.I8 ).WithData( levels ).Finish();
				Scene.RenderAttributes.Set( "QuakeLightLevels", texture );
			}
			else texture.Update( levels );
		}
		Scene.RenderAttributes.Set( "QuakeLightLevelMask", Mask );
		Revision++;
	}

	protected override void OnDestroy()
	{
		if ( texture is null ) return;
		Scene.RenderAttributes.Set( "QuakeLightLevelMask", 0u );
		texture.Dispose();
	}
}
