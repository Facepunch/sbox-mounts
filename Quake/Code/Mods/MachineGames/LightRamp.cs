namespace Quake.Mods.MachineGames;

[Hide]
public sealed class LightRamp : Component
{
	[Property] public SwitchableLight Light { get; set; }
	[Property] public float Duration { get; set; } = 1;
	[Property] public int Steps { get; set; } = 13;
	private float fraction;
	private int direction;

	protected override void OnStart() => fraction = Light.IsValid() && Light.StartsOff ? 0 : 1;

	public void Activate()
	{
		if ( !Networking.IsHost || !Light.IsValid() ) return;
		direction = direction != 0 ? -direction : fraction == 0 ? 1 : -1;
	}

	protected override void OnFixedUpdate()
	{
		if ( direction == 0 || !Light.IsValid() ) return;
		fraction = (fraction + direction * Time.Delta / Duration).Clamp( 0, 1 );
		Light.Level = System.Math.Min( (int)(fraction * Steps), Steps - 1 );
		if ( fraction is 0 or 1 ) direction = 0;
	}
}
