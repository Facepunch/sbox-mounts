namespace GoldSrc.BrutalHalfLife;

[Hide]
public sealed class BfgImpactLight : Component
{
	PointLight _light;
	float _initialRadius;
	TimeSince _age;

	internal static void Show( Vector3 position )
	{
		var go = new GameObject( false, "BFG impact light" );
		go.NetworkMode = NetworkMode.Never;
		go.WorldPosition = position;
		var effect = go.AddComponent<BfgImpactLight>();
		effect._initialRadius = Game.Random.Int( 170, 230 );
		effect._age = 0;
		effect._light = go.AddComponent<PointLight>();
		var tint = (byte)Game.Random.Int( 0, 255 );
		effect._light.LightColor = new Color32( tint, 255, tint, 255 );
		effect._light.Radius = effect._initialRadius;
		effect._light.Shadows = false;
		go.AddComponent<TemporaryEffect>().DestroyAfterSeconds = 0.7f;
		go.Enabled = true;
	}

	protected override void OnUpdate()
	{
		_light.Radius = System.MathF.Max( 0, _initialRadius - 250 * _age );
	}
}
