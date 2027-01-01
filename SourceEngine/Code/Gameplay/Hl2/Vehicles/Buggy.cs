namespace Source1.Hl2;

public sealed partial class Buggy : Jeep
{
	internal static void Build( EntityPrefab prefab ) =>
		CreateJeep<Buggy>( prefab, "Drive Buggy", new( -37, 9, 10 ), new( -42.43f, 9.48f, 54.74f ) );

	protected override Vector3 EnginePosition => new( -75, 0, 34 );
	protected override (float Force, float MaxMph) Boost => (1.5f, 50);
	protected override string SoundPrefix => "ATV_";
	protected override Wheel[] Wheels => Axles;

	static readonly Wheel[] Axles =
	[
		new( 43.36f, 41.29f, 19.14f, 9, 25.44f, 10.84f ),
		new( 43.36f, -41.29f, 19.14f, 9, 25.44f, 10.84f ),
		new( -92.36f, 45.23f, 20.62f, 14, 27.05f, 13.2f ),
		new( -92.36f, -45.23f, 20.62f, 14, 27.05f, 13.2f )
	];

	protected override void Animate()
	{
		base.Animate();
		AnimateCannon();
		AnimateLid();
	}
}
