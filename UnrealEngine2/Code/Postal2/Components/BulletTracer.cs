using Sandbox;

namespace UnrealEngine2.Postal2.Weapons;

public sealed class BulletTracer : Component, ITargetedEffect
{
	[Property] public Material Material { get; set; }
	[Property] public Vector2 Lifetime { get; set; }
	[Property] public float Width { get; set; }
	[Property] public float FadeStart { get; set; }

	Vector3 direction, halfSpan;
	float age, life;
	SceneLineObject line;

	public void SetTarget( SceneAnchor target )
	{
		var delta = target.Position - WorldPosition;
		direction = delta.Normal;
		WorldPosition += delta * 0.5f;
		halfSpan = direction * (0.3f * System.MathF.Min( delta.Length, 3000 * Units.InchesPerUnit ));
		life = Game.Random.Float( Lifetime.x, Lifetime.y );
		age = 0;
	}

	protected override void OnUpdate()
	{
		age += Time.Delta;
		if ( age >= life ) GameObject.Destroy();
	}

	protected override void OnPreRender()
	{
		if ( !Graphics.IsAvailable || age >= life ) return;
		line ??= new SceneLineObject( Scene.SceneWorld ) { Material = Material, Opaque = false };
		var center = WorldPosition + direction * (10 * Units.InchesPerUnit * age);
		var color = Color.White * ((life - age) / (life - FadeStart)).Clamp( 0, 1 );
		line.StartLine();
		line.AddLinePoint( center - halfSpan, color, Width, 0 );
		line.AddLinePoint( center + halfSpan, color, Width, 1 );
		line.EndLine();
	}

	protected override void OnDisabled()
	{
		line?.Delete();
		line = null;
	}
}
