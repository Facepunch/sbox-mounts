namespace UnrealEngine5;

internal sealed class MaterialLoader( string name ) : ResourceLoader<GameMount>
{
	protected override object Load() => Host.CreateMaterial( Path, Host.ReadMaterial( name ) );
}
