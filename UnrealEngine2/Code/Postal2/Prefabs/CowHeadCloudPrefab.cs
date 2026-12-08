using Sandbox;
using Sandbox.Mounting;

namespace UnrealEngine2.Postal2.Weapons;

internal sealed class CowHeadCloudPrefab( string particles, float radius, float damage, float fullRadius = 0, float lifespan = 0 ) : ResourceLoader<GameMount>
{
	protected override object Load()
	{
		var builder = new PrefabBuilder().WithName( Path );
		using ( builder.Scope() )
		{
			Game.ActiveScene.Enabled = false;
			var root = new GameObject( true, "Cow Head cloud" ) { NetworkMode = NetworkMode.Object };
			var visual = GameObject.GetPrefab( $"mount://{Host.Ident}/{particles}" );
			CowHeadCloud cloud;
			if ( fullRadius > 0 )
			{
				var expanding = root.AddComponent<ExpandingCowHeadCloud>();
				expanding.Particles = visual;
				expanding.FullRadius = fullRadius;
				cloud = expanding;
			}
			else
			{
				var puff = root.AddComponent<CowHeadPuff>();
				puff.Particles = visual;
				var expiry = root.AddComponent<TemporaryEffect>();
				expiry.DestroyAfterSeconds = lifespan;
				expiry.WaitForChildEffects = false;
				cloud = puff;
			}
			cloud.Radius = radius;
			cloud.DamagePerSecond = damage;
		}
		return builder.Create();
	}
}
