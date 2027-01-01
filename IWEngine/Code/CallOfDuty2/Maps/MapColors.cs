namespace IWEngine.CallOfDuty2;

/// <summary>
/// Shows a map in its own colours. The original puts them on the screen as they are, but Sandbox makes everything look like film,
/// glow and get darker in corners, so all of that has to wait while someone is here.
/// </summary>
[Hide]
public sealed class MapColors : Component
{
	[ConVar( "cod2.brightness", ConVarFlags.Saved, Help = "How bright the maps of Call of Duty 2 are, from 0.5 to 2. 1 is like in the original." )]
	public static float Bright { get; set; } = 1;

	Tonemapping _film;
	readonly List<Component> _waiting = [];

	protected override void OnUpdate()
	{
		if ( Application.IsDedicatedServer || Scene.Camera is not { IsValid: true } camera ) return;
		if ( !_film.IsValid() || _film.GameObject != camera.GameObject )
		{
			Clear();
			foreach ( var other in camera.GetComponents<Component>().Where( x => x is Bloom or Tonemapping or AmbientOcclusion or ScreenSpaceReflections ).ToArray() )
			{
				other.Enabled = false;
				_waiting.Add( other );
			}
			_film = camera.AddComponent<Tonemapping>();
			_film.Flags |= ComponentFlags.NotSaved | ComponentFlags.NotNetworked | ComponentFlags.Hidden;
			_film.Mode = Tonemapping.TonemappingMode.Linear;
			_film.AutoExposureEnabled = false;
		}
		_film.ExposureCompensation = MathF.Log2( Math.Clamp( Bright, 0.5f, 2 ) );
	}

	void Clear()
	{
		if ( _film.IsValid() ) _film.Destroy();
		foreach ( var other in _waiting ) if ( other.IsValid() ) other.Enabled = true;
		_waiting.Clear();
		_film = null;
	}

	protected override void OnDisabled() => Clear();
	protected override void OnDestroy() => Clear();
}
