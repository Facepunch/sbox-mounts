namespace Quake.Mods.Hipnotic;

[Hide]
public sealed class TriggeredSound : Component
{
	[Property] public SoundEvent Sample { get; set; }
	[Property] public float Volume { get; set; } = 1;
	[Property] public float Attenuation { get; set; } = 1;
	[Property] public bool Toggle { get; set; }
	[Property] public bool Replace { get; set; } = true;

	[Sync( SyncFlags.FromHost ), Change( nameof( OnSwitched ) )] private bool Playing { get; set; }
	private SoundHandle current;

	public void Activate()
	{
		if ( !Networking.IsHost ) return;
		if ( Toggle ) Playing = !Playing;
		else PlayOnce();
	}

	protected override void OnEnabled()
	{
		if ( Playing ) Play();
	}

	protected override void OnDisabled() => current?.Stop();

	private void OnSwitched( bool previous, bool playing )
	{
		if ( playing && Active ) Play();
		else current?.Stop();
	}

	[Rpc.Broadcast( NetFlags.HostOnly )]
	private void PlayOnce() => Play();

	private void Play()
	{
		if ( Application.IsHeadless || !Sample.IsValid() ) return;
		if ( Replace ) current?.Stop();
		current = Sound.Play( Sample, WorldPosition );
		if ( !current.IsValid() ) return;
		current.Volume = Volume;
		current.DistanceAttenuation = Attenuation > 0;
		if ( Attenuation > 0 ) current.Distance = 1000 / Attenuation;
	}
}
