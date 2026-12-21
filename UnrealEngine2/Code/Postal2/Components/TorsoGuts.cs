using Sandbox;

namespace UnrealEngine2.Postal2.Npcs;

public sealed class TorsoGuts : Component
{
	public record struct Settings( string Model, Rotation Rotation, Vector3 Scale, float Growth, float Slide );
	[Property] public Vector2 Speed { get; set; }
	[Property] public Vector2 Limit { get; set; }
	[Property] public float Delay { get; set; }
	TimeSince age;

	internal static void Create( Settings data, GameObject spine, bool spawn )
	{
		var obj = new GameObject( spine, false, "Torso guts" ) { NetworkMode = NetworkMode.Object, LocalTransform = new Transform( Vector3.Zero, data.Rotation, data.Scale ) };
		obj.AddComponent<ModelRenderer>().Model = Model.Load( data.Model );
		var guts = obj.AddComponent<TorsoGuts>();
		guts.Delay = Game.Random.Float( 2, 4 );
		guts.Speed = new( data.Growth, data.Slide );
		guts.Limit = new( Game.Random.Float( 0.7f, 1.1f ), Game.Random.Float( -12, -8 ) * Units.InchesPerUnit );
		obj.Enabled = true;
		if ( spawn ) obj.NetworkSpawn( true, null );
	}

	protected override void OnStart() => age = 0;

	protected override void OnUpdate()
	{
		if ( IsProxy || age < Delay ) return;
		float elapsed = age - Delay;
		float steps = System.MathF.Floor( elapsed * 2 );
		float scale = System.MathF.Min( Limit.x, LocalScale.x + Speed.x * System.MathF.Pow( 0.9f, steps ) * Time.Delta );
		float x = System.MathF.Max( Limit.y, LocalPosition.x + Speed.y * System.MathF.Pow( 0.95f, steps ) * Time.Delta );
		LocalScale = LocalScale.WithX( scale );
		LocalPosition = LocalPosition.WithX( x );
		if ( elapsed >= 25 || (scale == Limit.x && x == Limit.y) ) Enabled = false;
	}
}
