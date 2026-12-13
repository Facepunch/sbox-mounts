namespace Quake.Mods.Hipnotic;

[Hide]
public sealed class Waterfall : Component
{
	[Property] public BoxCollider Field { get; set; }
	[Property] public Vector3 Current { get; set; }
	[Property] public float Turbulence { get; set; }

	protected override void OnFixedUpdate()
	{
		if ( !Field.IsValid() ) return;
		foreach ( var player in Field.Touching.Where( c => c.IsValid() ).Select( c => c.GetComponentInParent<PlayerController>() ).Distinct() )
		{
			if ( !player.IsValid() || player.IsProxy || !player.Body.IsValid() ) continue;
			var jitter = new Vector3( Game.Random.Float( -0.5f, 0.5f ), Game.Random.Float( -0.5f, 0.5f ), 0 );
			player.Body.Velocity += Current + jitter * Turbulence;
		}
	}
}
