using Sandbox;

namespace UnrealEngine2.Postal2.Npcs;

public sealed class ProtestCrowd : Component
{
	public record struct Waypoint( Vector3 Position, float Speed );
	[Property] public Waypoint[] Route { get; set; } = [];
	[Property] public ProtestCrowd[] LinkedRows { get; set; }
	[Property] public MountedPawn[] Members { get; set; } = [];
	[Property] public MountedPawn.VoiceLine[] Chants { get; set; } = [];
	[Property] public int Repetitions { get; set; } = 8;
	[Property] public bool Shuffle { get; set; } = true;
	[Property] public float Distance { get; set; }
	[Property] public float Volume { get; set; }
	[Property] public float Pitch { get; set; }
	[Sync( SyncFlags.FromHost )] int Track { get; set; }
	[Sync( SyncFlags.FromHost )] float Started { get; set; }
	float played = float.NegativeInfinity;
	int chant, repeats;
	TimeUntil next;
	SoundHandle voice;

	protected override void OnUpdate()
	{
		if ( Members.Length == 0 || Chants.Length == 0 ) return;
		if ( Networking.IsHost && next <= 0 )
		{
			if ( repeats == 0 && Shuffle ) chant = Game.Random.Int( Chants.Length - 1 );
			Track = chant + 1;
			Started = Time.Now;
			next = Chants[chant].Duration / Pitch;
			if ( ++repeats >= Repetitions )
			{
				repeats = 0;
				chant = (chant + 1) % Chants.Length;
			}
		}

		if ( Application.IsDedicatedServer || Track == 0 || Started == played ) return;
		var singer = Members[Members.Length / 2];
		if ( !singer.IsValid() ) return;
		played = Started;
		var track = Chants[Track - 1];
		if ( SoundFile.Load( track.Path ) is not { } file ) return;
		voice?.Stop();
		voice = Sound.PlayFile( file );
		if ( !voice.IsValid() ) return;
		voice.Position = singer.WorldPosition;
		voice.LocalTransform = global::Transform.Zero;
		voice.Volume = Volume;
		voice.Pitch = Pitch;
		voice.Distance = Distance;
		voice.Falloff = Base.GameMount.AmbientFalloff;
		voice.Parent = singer.GameObject;
		voice.FollowParent = true;
		var elapsed = (Time.Now - Started) * Pitch;
		if ( elapsed > 0 && elapsed < track.Duration ) voice.Time = elapsed;
	}

	internal void Disrupt( GameObject attacker )
	{
		if ( LinkedRows is null ) { Disperse( attacker ); return; }
		foreach ( var crowd in LinkedRows )
			if ( crowd.IsValid() ) crowd.Disperse( attacker );
	}

	void Disperse( GameObject attacker )
	{
		foreach ( var pawn in Members )
			if ( pawn.IsValid() && pawn.Protest == this ) pawn.LeaveProtest( attacker );
		GameObject.Destroy();
	}

	protected override void OnDestroy() => voice?.Stop();
}
