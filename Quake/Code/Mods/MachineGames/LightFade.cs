namespace Quake.Mods.MachineGames;

[Hide]
public sealed class LightFade : Component, Component.DontExecuteOnServer
{
	[Property] public Light Light { get; set; }
	[Property] public float Intensity { get; set; }
	[Property] public float Start { get; set; }
	[Property] public float End { get; set; }

	protected override void OnUpdate()
	{
		if ( !Light.IsValid() || Scene.Camera is not { } camera ) return;
		float distance = camera.WorldPosition.DistanceSquared( WorldPosition );
		bool visible = distance < End * End;
		if ( visible )
			Light.Intensity = distance <= Start * Start ? Intensity
				: Intensity * (End - System.MathF.Sqrt( distance )) / (End - Start);
		Light.Enabled = visible;
	}
}
