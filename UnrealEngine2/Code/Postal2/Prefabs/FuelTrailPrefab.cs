using Sandbox;
using Sandbox.Mounting;

namespace UnrealEngine2.Postal2.Weapons;

internal sealed class FuelTrailPrefab( string marks, string starter, float flameSpeed, float spacing, float radius, float length, float life, FuelTrailPrefab.Burn burn ) : ResourceLoader<GameMount>
{
	internal readonly record struct Burn( string Fire, string Smoke, float Spacing, float Fade, float Wait, float Damage, float Radius, float Height, float Lifetime, float Health );

	protected override object Load()
	{
		var builder = new PrefabBuilder().WithName( Path );
		using ( builder.Scope() )
		{
			Game.ActiveScene.Enabled = false;
			var root = new GameObject( true, "Fuel trail" ) { NetworkMode = NetworkMode.Object };
			var trail = root.AddComponent<FuelTrail>();
			trail.MarkPrefab = GameObject.GetPrefab( $"mount://{Host.Ident}/{marks}" );
			trail.StarterPrefab = GameObject.GetPrefab( $"mount://{Host.Ident}/{starter}" );
			trail.FlameSpeed = flameSpeed * Units.InchesPerUnit;
			trail.Spacing = spacing * Units.InchesPerUnit;
			trail.ContactRadius = radius * Units.InchesPerUnit;
			trail.MaximumLength = length * Units.InchesPerUnit;
			trail.Lifetime = life;
			trail.FirePrefab = GameObject.GetPrefab( $"mount://{Host.Ident}/{burn.Fire}" );
			trail.SmokePrefab = GameObject.GetPrefab( $"mount://{Host.Ident}/{burn.Smoke}" );
			trail.FireSpacing = burn.Spacing * Units.InchesPerUnit;
			trail.FadeTime = burn.Fade;
			trail.WaitAfterFade = burn.Wait;
			trail.BurnLifetime = burn.Lifetime;
			trail.FireHealth = burn.Health;
			trail.DamagePerSecond = burn.Damage;
			trail.BurnRadius = burn.Radius * Units.InchesPerUnit;
			trail.BurnHeight = burn.Height * Units.InchesPerUnit;
		}
		return builder.Create();
	}
}
