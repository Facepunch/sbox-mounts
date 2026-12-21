using Sandbox.Mounting;

namespace SourceEngine2.Base;

sealed class PostProcessLoader( Content content, string profile ) : ResourceLoader<GameMount>
{
	protected override object Load() => content.ReadDependency( profile ) is { } bytes
		? Host.CreatePostProcessMaterial( Path, CompiledResource.Read( bytes ).ReadData() ) : null;
}
