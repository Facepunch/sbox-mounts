using Sandbox;
using Sandbox.Mounting;

namespace UnrealEngine2.Postal2.Npcs;

internal sealed class PawnPrefab( string title, string model, string idle, PawnSetup setup ) : ResourceLoader<GameMount>
{
	protected override object Load()
	{
		var path = $"mount://{Host.Ident}/{model}";
		var builder = new PrefabBuilder().WithName( Path ).WithMetadata( "Title", title )
			.WithMetadata( "Group", Host.Title ).WithMetadata( "PreviewModel", path ).WithMetadata( "PreviewSequence", idle );
		using ( builder.Scope() )
		{
			Game.ActiveScene.Enabled = false;
			if ( setup.Create() is null ) return null;
		}
		return builder.Create();
	}
}
