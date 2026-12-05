using Sandbox;
using Sandbox.Mounting;

namespace UnrealEngine2.Postal2.Npcs;

internal sealed class BodyFirePrefab( string effect, float lifetime, float damage, float health ) : ResourceLoader<GameMount>
{
	internal const string AssetPath = "effects/body_fire.prefab";

	protected override object Load()
	{
		var builder = new PrefabBuilder().WithName( Path );
		using ( builder.Scope() )
		{
			Game.ActiveScene.Enabled = false;
			var root = new GameObject( true, "Body fire" ) { NetworkMode = NetworkMode.Object };
			var fire = root.AddComponent<BodyFire>();
			fire.Lifetime = lifetime;
			fire.Health = health;
			fire.DamagePerSecond = damage;
			fire.Effect = GameObject.GetPrefab( $"mount://{Host.Ident}/{effect}" );
		}
		return builder.Create();
	}
}
