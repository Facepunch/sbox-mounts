namespace Quake.Mods.ArcaneDimensions;

[Hide]
public sealed class AmbientSound : Component
{
	[Property] public string Primary { get; set; }
	[Property] public string Alternate { get; set; }
	[Property] public string StopSample { get; set; }
	[Property] public float Volume { get; set; }
	[Property] public float Attenuation { get; set; }
	[Property] public float StartDelay { get; set; }
	[Property] public float Interval { get; set; } = 2;
	[Property] public float Variation { get; set; }
	[Property] public bool PlayOnce { get; set; }
	[Property] public bool Retrigger { get; set; }
	[Property] public bool StartsOff { get; set; }
	[Property] public bool FinishOnStop { get; set; }
	[Property] public Doo OnPlay { get; set; }

	private bool played, spent;
	private int scheduleVersion;
	private SoundHandle current;

	protected override void OnStart()
	{
		if ( !Networking.IsHost || StartsOff || Retrigger || scheduleVersion != 0 ) return;
		float delay = StartDelay > 0 ? StartDelay * Game.Random.Float( 1, 2 ) : 0;
		_ = RunSchedule( ++scheduleVersion, delay );
	}

	private async Task RunSchedule( int version, float delay )
	{
		while ( true )
		{
			if ( delay > 0 ) await GameTask.DelaySeconds( delay );
			if ( !IsValid || !Active || version != scheduleVersion ) return;
			played = true;
			spent = PlayOnce;
			PlaySample( Alternate is not null && Game.Random.Float( 0, 1 ) < 0.5f ? Alternate : Primary );
			this.RunDoo( OnPlay, c => c.SetArgument( "user", GameObject ) );
			if ( PlayOnce || Retrigger || version != scheduleVersion ) return;
			delay = (Interval > 0 ? Interval : 2) + Game.Random.Float( 0, Variation );
		}
	}

	public void Activate()
	{
		if ( !Networking.IsHost || spent ) return;
		if ( !played || Retrigger ) TurnOn();
		else TurnOff();
	}

	public void TurnOn()
	{
		if ( !Networking.IsHost || spent ) return;
		_ = RunSchedule( ++scheduleVersion, 0 );
	}

	public void TurnOff()
	{
		if ( !Networking.IsHost ) return;
		scheduleVersion++;
		if ( !played || spent ) return;
		played = false;
		if ( StopSample is not null || !FinishOnStop ) PlaySample( StopSample );
	}

	[Rpc.Broadcast( NetFlags.HostOnly )]
	private void PlaySample( string path )
	{
		current?.Stop();
		current = MapAudio.PlayLocal( path, WorldPosition, Volume );
		if ( !current.IsValid() ) return;
		current.DistanceAttenuation = Attenuation > 0;
		if ( Attenuation > 0 ) current.Distance = 1000 / Attenuation;
	}

	protected override void OnDisabled()
	{
		scheduleVersion++;
		current?.Stop();
	}
}
