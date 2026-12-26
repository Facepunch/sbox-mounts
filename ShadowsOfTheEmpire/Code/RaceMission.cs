using Sandbox;
using System;
using System.Linq;
using System.Collections.Generic;

namespace ShadowsOfTheEmpire;

// 4349C0 owns race consequences even if no camera renders the progress strip.
internal sealed class RaceResult
{
	internal float Clock = -100, Delay, Previous;
	internal int Message;
	internal float Transition;
	internal bool Finishing => Clock >= 0 || Transition > 0;
	internal bool Complete { get; private set; }
	internal float WrongWay;
	internal bool Checkpoint;
	internal int Voice;
	internal bool Arrived;

	internal void Advance( int[] ranks, int[] states, RaceRivals rivals, float drive, float dt )
	{
		Voice = 0;
		Arrived = Checkpoint = false;
		if ( Complete ) return;
		if ( Transition > 0 )
		{
			Transition -= dt;
			Complete = Transition <= 0;
			return;
		}
		// 433DA1. Wait expiry is strict and checked before the decrement.
		switch ( Message )
		{
			case 0: Delay = 4; Message = 1; break;
			case 1 when Delay < 0: Voice = 24; Message = 2; break;
			case 10: Voice = 26; Delay = 5; Message = 11; break;
			case 29: Delay = 2; Message = 30; break;
			case 30 when Delay < 0: Voice = 29; Message = 31; break;
		}
		Delay -= dt;
		float score = ranks[0] * 1.0416667461395264f;
		Checkpoint = score != Previous;
		if ( score < Previous && drive > .02 ) WrongWay = 2;
		else WrongWay = Math.Max( 0, WrongWay - dt );
		Previous = score;
		int count = 0;
		for ( int i = 1; i < states.Length; i++ )
		{
			if ( states[i] == 6 ) continue;
			float progress = ranks[i] * 1.0416667461395264f;
			// Sandbox allows unlimited retries and finishing behind a rival.
			if ( progress >= 97 && !rivals.IsLinked( i ) && !rivals.GluePending() && score >= 95 )
				rivals.MarkReleased( i );
			if ( states[i] == 4 ) continue;
			count++;
			if ( progress > 90 && Message < 10 ) Message = 10;
		}
		if ( count == 0 && Message < 20 ) Message = 29;
		if ( score > 99 && Clock < -2 ) { Clock = 5; Arrived = true; }
		if ( Clock >= 0 && (Clock -= dt) <= 0 ) Transition = 2;
	}
}

public sealed class RaceMission : Component
{
	[Property] public GameObject[] Bikes { get; set; }
	internal RaceWorld World { get; private set; }
	internal RaceRivals Rivals { get; private set; }
	internal RaceResult Result { get; } = new();
	readonly int[] regions = new int[11], states = new int[11], ranks = new int[11];
	readonly float[] rolls = new float[11];
	Swoop player, starter;
	readonly List<Swoop> bikes = new();
	internal readonly RaceAudio Audio = new();
	internal RaceMotion Motion;
	internal void Cue( int id, float pitch, Vector3 at )
	{
		Audio.Play( id, pitch, at );
		if ( Networking.IsActive && Motion.IsValid() && Motion.GameObject.Network.Active )
			Motion.ContactSound( id, pitch, at );
	}
	PilotClock clock;
	bool running;

	internal void Register( Swoop bike )
	{
		if ( !bikes.Contains( bike ) ) bikes.Add( bike );
	}

	internal void Unregister( Swoop bike ) => bikes.Remove( bike );
	internal bool Leads( Swoop bike ) => player == bike;
	LevelData.RivalData activeData;
	SoundHandle song, voice, chime;
	Transform checkpoint;
	internal int Region => regions[0];
	public int ChallengePoints { get; private set; }
	public bool Complete => Result.Complete;
	public bool Finished => Complete;

	protected override void OnStart()
	{
		if ( Scene.IsEditor ) return;
		song = EchoEncounter.StartMusic( "08" );
		if ( !Networking.IsHost ) return;
		World = GetComponent<RaceWorld>();
		World.Pickup = Pickup;
		checkpoint = Bikes[0].WorldTransform;
		regions[0] = -1;
	}

	void Pickup( int id, bool life )
	{
		if ( !life ) ++ChallengePoints;
		chime?.Stop();
		chime = Play( "beeps" );
	}

	static SoundHandle Play( string name )
	{
		var sound = SoundFile.Load( $"mount://sote/sounds/{name}.vsnd" );
		if ( sound == null || !sound.IsValid ) return null;
		var handle = Sound.Play( new SoundEvent { Sounds = [sound], UI = true } );
		if ( handle != null ) { handle.ListenLocal = true; handle.Volume = 30000f/32700; }
		return handle;
	}

	float retry;
	protected override void OnFixedUpdate()
	{
		if ( Scene.IsEditor || !Networking.IsHost || !World.IsValid() ) return;
		if ( Finished )
		{
			if ( retry > 0 && (retry -= Time.Delta) <= 0 ) Depart();
			return;
		}
		if ( RaceLevel.Current?.Rivals is not {} data ) return;
		if ( data != activeData )
		{
			Rivals?.Dispose();
			activeData = data;
			Rivals = new RaceRivals( data, Bikes.ToArray() ) { Cue = Cue };
		}
		if ( starter.IsValid() || bikes.Count > 0 ) return;
		var obj = GameObject.GetPrefab( "vehicles/sote/swoop.prefab" ).Clone( checkpoint );
		var bike = obj.GetComponent<Swoop>();
		bike.Race = this;
		if ( !bike.PrepareSeat() || !bike.ClearSpawn( checkpoint ) || Networking.IsActive && !obj.NetworkSpawn() )
		{
			obj.Destroy();
			return;
		}
		starter = bike;
	}

	// One PC clock and formation. Registered bikes retain independent
	// input, terrain response and retries. No seat means no new progress.
	protected override void OnUpdate()
	{
		Audio.Balance();
		if ( Scene.IsEditor || !Networking.IsHost || Rivals == null || Finished || !World.IsValid() ) return;
		for ( int i = bikes.Count - 1; i >= 0; --i )
		{
			var bike = bikes[i];
			if ( !bike.IsValid() ) { bikes.RemoveAt( i ); continue; }
			if ( bike.Active ) bike.BeginRaceFrame( clock );
		}
		bool moving = false;
		foreach ( var bike in bikes )
			if ( bike.Active && (bike.Occupied || bike.RaceState != 0) ) { moving = true; break; }
		if ( !moving && !Result.Finishing )
		{
			if ( running ) { Rivals.Silence(); Audio.Stop(); }
			running = false;
			player = null;
			return;
		}
		running = true;
		double ticks = Math.Clamp( Time.Delta, 0, .25f ) * 60.0;
		PilotInput empty = default;
		while ( !Finished && clock.Next( ref ticks, ref empty, out _ ) )
		{
			Swoop best = null;
			int rank = -1;
			foreach ( var bike in bikes )
			{
				if ( !bike.Active || !bike.Occupied ) continue;
				int next = bike.CourseRank();
				if ( next > rank || next == rank && bike == player ) { best = bike; rank = next; }
			}
			if ( !Result.Finishing ) player = best;
			if ( !player.IsValid() || !player.Active ) player = best;
			if ( player.IsValid() ) Rivals.Follow( player.GameObject );
			foreach ( var bike in bikes )
				if ( bike.Active && bike != player && (bike.Occupied || bike.RaceState != 0) ) bike.RaceTick();
			if ( player.IsValid() ) player.RaceTick();
			else if ( Result.Finishing ) Advance( Region, 0, 0, 1f / 60 );
			else if ( running ) { Rivals.Silence(); running = false; }
		}
		foreach ( var bike in bikes ) if ( bike.IsValid() && bike.Active ) bike.EndRaceFrame();
	}

	internal void Advance( int region, int state, float drive, float dt )
	{
		if ( Finished ) return;
		World.Advance( region, dt );
		regions[0] = region;
		states[0] = state;
		for ( int i = 0; i < 11; ++i )
		{
			if ( i != 0 ) { states[i] = Rivals.State( i ); regions[i] = Rivals.Region( i ); }
			ranks[i] = regions[i] < 0 ? 0 : RaceWorld.Rank( regions[i] );
			rolls[i] = i == 0 ? 0 : Rivals.RollAngle( i );
		}
		flash = !flash;
		Result.Advance( ranks, states, Rivals, drive, dt );
		if ( Result.Checkpoint && state == 0 && player.IsValid() ) checkpoint = player.WorldTransform;
		if ( Result.Voice != 0 ) { voice?.Stop(); voice = Play( $"ilb{Result.Voice}" ); }
		if ( Result.Arrived && player.IsValid() ) player.WorldPosition = WorldTransform.PointToWorld( new Vector3(1696,-259,WorldTransform.PointToLocal( player.WorldPosition ).z/PcMeshes.SwoopScale) * PcMeshes.SwoopScale );
		if ( !Finished ) return;
		Rivals.Dispose();
		Rivals = null;
		for ( int i = 1; i < Bikes.Length; i++ )
			if ( Bikes[i].IsValid() ) Bikes[i].Enabled = false;
		World.Pickup = null;
		Depart();
	}

	void Depart()
	{
		if ( !CampaignTransfer.FinishRace( this ) )
		{
			retry = 2;
			return;
		}
		foreach ( var bike in bikes )
			if ( bike.IsValid() && bike.GetComponent<BaseChair>() is {} chair &&
				chair.GetOccupant() is {} rider && rider.IsValid() ) chair.Eject( rider );
	}

	// Mirror the exact inputs consumed by RaceHud. Do not derive rank or
	// flash from interpolated bike positions or a guest render clock.
	internal Guid PublishStrip( NetDictionary<int, Vector3> markers, out bool phase )
	{
		phase = flash;
		if ( !player.IsValid() || Finished ) return Guid.Empty;
		for ( int i = 0; i < ranks.Length; ++i )
		{
			var value = new Vector3( ranks[i], states[i], rolls[i] );
			if ( !markers.TryGetValue( i, out var old ) || old != value ) markers[i] = value;
		}
		return player.Id;
	}

	internal void RestoreStrip( NetDictionary<int, Vector3> markers, bool phase, Guid id )
	{
		if ( id == Guid.Empty || markers.Count != ranks.Length ||
			Scene.Directory.FindComponentByGuid( id ) is not Swoop bike || !bike.IsValid() ) return;
		for ( int i = 0; i < ranks.Length; ++i )
		{
			var value = markers[i];
			ranks[i] = (int)value.x;
			states[i] = (int)value.y;
			rolls[i] = value.z;
		}
		flash = phase;
		player = bike;
	}

	internal Transform Checkpoint => checkpoint;
	bool flash;
	internal void Draw() => RaceHud.Draw( ranks, states, rolls, flash );

	protected override void OnDestroy()
	{
		if ( World.IsValid() ) World.Pickup = null;
		if ( starter.IsValid() ) starter.GameObject.Destroy();
		foreach ( var bike in bikes ) if ( bike.IsValid() ) bike.LeaveRace();
		bikes.Clear();
		voice?.Stop();
		chime?.Stop();
		song?.Stop();
		Audio.Stop();
		Rivals?.Dispose();
		Rivals = null;
	}
}
