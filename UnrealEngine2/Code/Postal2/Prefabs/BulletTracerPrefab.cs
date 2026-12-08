using Sandbox;
using Sandbox.Mounting;
using UnrealEngine2.Formats;

namespace UnrealEngine2.Postal2.Weapons;

internal sealed class BulletTracerPrefab( UnrealParticleEmitter sprite, string material ) : ResourceLoader<GameMount>
{
	internal const string AssetPath = "effects/Postal2Game/BulletTracer.prefab";

	protected override object Load()
	{
		var builder = new PrefabBuilder().WithName( Path );
		using ( builder.Scope() )
		{
			Game.ActiveScene.Enabled = false;
			var root = new GameObject( true, "Bullet tracer" ) { NetworkMode = NetworkMode.Never };
			var tracer = root.AddComponent<BulletTracer>();
			tracer.Material = Material.Load( $"mount://{Host.Ident}/{material}" );
			tracer.Width = sprite.Size.x * Units.InchesPerUnit;
			tracer.Lifetime = sprite.Life;
			tracer.FadeStart = sprite.FadeOutStart;
		}
		return builder.Create();
	}
}
