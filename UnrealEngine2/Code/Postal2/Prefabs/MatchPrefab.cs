using Sandbox;
using Sandbox.Mounting;
using UnrealEngine2.Formats;

namespace UnrealEngine2.Postal2.Weapons;

internal sealed class MatchPrefab( string flame, string smoke, Vector3 acceleration, float radius, float contactRadius, float lifetime, float fade, float wait, UnrealLight light ) : ResourceLoader<GameMount>
{
	protected override object Load()
	{
		var builder = new PrefabBuilder().WithName( Path );
		using ( builder.Scope() )
		{
			Game.ActiveScene.Enabled = false;
			var root = new GameObject( true, "Lit match" ) { NetworkMode = NetworkMode.Object };
			var match = root.AddComponent<ThrownMatch>();
			match.Acceleration = acceleration * Units.InchesPerUnit;
			match.Radius = radius * Units.InchesPerUnit;
			match.ContactRadius = contactRadius * Units.InchesPerUnit;
			match.Lifetime = lifetime;
			match.Smoke = GameObject.GetPrefab( $"mount://{Host.Ident}/{smoke}" );
			match.Light = root.AddComponent<PointLight>();
			match.Light.Shadows = false;
			match.Light.LightColor = light.Tint;
			match.LightRadius = light.Radius;
			match.LightBrightness = light.Brightness;
			match.Light.Radius = UnrealLight.WorldRadius( light.Radius ) * Units.InchesPerUnit;
			match.Light.Intensity = UnrealLight.Intensity( light.Brightness );
			match.FadeTime = fade;
			match.WaitAfterFade = wait;
			var visual = GameObject.GetPrefab( $"mount://{Host.Ident}/{flame}" ).Clone( Transform.Zero, root );
			visual.NetworkMode = NetworkMode.Snapshot;
			match.Flame = visual.Components.Get<ParticleEffect>( FindMode.EverythingInSelfAndDescendants );
			match.FlameSize = new( match.Flame.InitialScale.ConstantA, match.Flame.InitialScale.ConstantB );
		}
		return builder.Create();
	}
}
