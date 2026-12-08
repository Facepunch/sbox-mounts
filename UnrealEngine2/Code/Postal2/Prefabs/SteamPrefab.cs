using Sandbox;
using Sandbox.Mounting;

namespace UnrealEngine2.Postal2.Weapons;

internal sealed class SteamPrefab( string mist, string sound, float play, float finish ) : ResourceLoader<GameMount>
{
	internal const string ShockPath = "entities/effects/Postal2Game/ShockerSteamEmitter.prefab";

	protected override object Load()
	{
		var builder = new PrefabBuilder().WithName( Path );
		using ( builder.Scope() )
		{
			Game.ActiveScene.Enabled = false;
			var root = new GameObject( true, "Steam" ) { NetworkMode = NetworkMode.Object };
			var steam = root.AddComponent<Steam>();
			steam.Mist = GameObject.GetPrefab( $"mount://{Host.Ident}/{mist}" );
			steam.PlayTime = play;
			steam.FinishTime = finish;
			if ( sound is not null )
			{
				steam.Sound = root.AddComponent<SoundPointComponent>();
				steam.Sound.Enabled = false;
				steam.Sound.SoundEvent = GameResource.Load<SoundEvent>( $"mount://{Host.Ident}/{sound}" );
			}
		}
		return builder.Create();
	}
}
