namespace UnrealEngine5;

internal sealed class TextureLoader( Package package ) : ResourceLoader<GameMount>
{
	protected override object Load()
	{
		var data = new TextureData( Host.Pak, package );
		return Texture.Create( data.Width, data.Height, data.Format )
			.WithName( Path ).WithMips( data.Mips ).WithStaticUsage().WithData( data.Pixels ).Finish();
	}
}
