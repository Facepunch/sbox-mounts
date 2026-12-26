using Sandbox;

namespace ShadowsOfTheEmpire;

// A shared script advances once, but crossing a floor belongs to a player.
// Keep only this and the preceding host pass, bounded by live controllers.
internal sealed class CampaignEntries
{
	System.Collections.Generic.Dictionary<PlayerController, int> previous = new(), current = new();

	internal void Begin()
	{
		(previous, current) = (current, previous);
		current.Clear();
	}

	internal int Previous( PlayerController pc ) => previous.TryGetValue( pc, out int region ) ? region : -1;

	internal bool Entered( PlayerController pc, int region )
	{
		bool first = !current.ContainsValue( region );
		current[pc] = region;
		return first && region != Previous( pc );
	}

	internal void Clear()
	{
		current.Clear();
		previous.Clear();
	}
}

public sealed partial class EchoEncounter
{
	internal static void PackedSound( int arg )
	{
		// 4862A4 swaps the operand, 44EBFF consumes low bytes in
		// sound, volume, pitch order. 46F8FF cancels the x0.25 pitch.
		var cue = SoundFile.Load( "mount://sote/sounds/atat_2_once.vsnd" );
		if ( cue == null || !cue.IsValid ) return;
		var oneShot = Sound.Play( new SoundEvent { Sounds = [cue], UI = true } );
		oneShot.Pitch = ((arg >> 16) & 255) / 32f;
		oneShot.Volume = ((arg >> 8) & 255) * (32000f / (255 * 32700));
	}

	// Mort and Trig share the idle and lock checks at 47C5C9.
	internal void TroopDied( int relay )
	{
		if ( Controls != null && (uint)relay < Controls.Length && Controls[relay].IsValid() )
			Controls[relay].Trigger();
	}

	[Property] public GallMessages Messages { get; set; }
	[Property] public GallFlight Flight { get; set; }
	[Property] public bool Campaign { get; set; }
	public bool LevelComplete { get; private set; }
	public int MessageSlot { get; private set; } = -1;
	public float MessageSeconds { get; private set; }
	// 413FCB initializes the clipping distance before region updates.
	const float DefaultFar = 5000;
	float aimFar = DefaultFar;
	int floorRegion = -1;
	float exitDelay = -1;
	bool transferRequested;
	CampaignEntries entries;

	bool OnTransferFloor( PlayerController pc, int region ) =>
		Living( pc ) && !pc.GetComponentInParent<BaseChair>().IsValid() && pc.GroundObject.IsValid() &&
		pc.GroundObject.GetComponent<EchoFloor>()?.Region == region;

	bool Occupied( LevelData.Control source )
	{
		if ( Rider( Player, source, floorRegion ) ) return true;
		foreach ( var pc in Scene.GetAllComponents<PlayerController>() )
		{
			if ( pc == Player ) continue;
			if ( Rider( pc, source, entries?.Previous( pc ) ?? -1 ) ) return true;
		}
		return false;
	}

	// The primary controller can itself be a remote passenger after respawn.
	bool Rider( PlayerController pc, LevelData.Control source, int previous ) =>
		OnTransferFloor( pc, source.RegionId ) ||
		(Level == 4 && previous == source.RegionId && Living( pc ) && pc.IsProxy &&
			!pc.GroundObject.IsValid() && !pc.GetComponentInParent<BaseChair>().IsValid() && AboveLift( pc, source ));

	void StepTransferFloors()
	{
		(entries ??= new()).Begin();
		foreach ( var pc in Scene.GetAllComponents<PlayerController>() )
		{
			if ( pc == Player || !Living( pc ) || pc.GetComponentInParent<BaseChair>().IsValid() ) continue;
			if ( !pc.GroundObject.IsValid() || pc.GroundObject.GetComponent<EchoFloor>() is not {} ground )
			{
				// Like floorRegion, keep the last entry across loss of contact.
				// Occupied still requires a live floor at TelP dispatch.
				entries.Entered( pc, entries.Previous( pc ) );
				continue;
			}
			if ( !entries.Entered( pc, ground.Region ) || OnTransferFloor( Player, ground.Region ) ) continue;
			foreach ( var control in Controls )
				if ( control.IsValid() && control.Source is { Enter: true, Transfer: true } spec &&
					spec.RegionId == ground.Region ) control.Trigger();
		}
	}
	Vector3 soundCenter;
	float soundRadius;
	SoundHandle scriptSound;

	void StepScripts()
	{
		if ( MessageSeconds > 0 && (MessageSeconds -= Time.Delta) <= 0 )
		{
			MessageSlot = -1;
			MessageSeconds = 0;
		}
		if ( scriptSound != null ) scriptSound.Position = SoundPosition();
		if ( exitDelay >= 0 && (exitDelay -= Time.Delta) < 0 )
		{
			if ( Level == 5 ) LevelComplete = true;
			else if ( Campaign && Level is 4 or 14 && transferRequested )
			{
				var source = Level == 14 ? CampaignTransfer.GallStart : CampaignTransfer.EchoStart;
				if ( !CampaignTransfer.TryBegin( this, source, Player ) ) exitDelay = 2;
				return;
			}
		}
		if ( Campaign && Level is 4 or 14 && !transferRequested ) StepTransferFloors();
		// A controller may survive death. Timers already armed keep running.
		if ( !Living( Player ) ) { floorRegion = -1; return; }
		var ground = Player.GroundObject;
		if ( !ground.IsValid() || ground.GetComponent<EchoFloor>() is not {} floor ) return;
		if ( playerProfile?.Advance( floor.Region, Player.EyePosition.z / PcMeshes.Scale, Time.Delta ) is { Enabled: true } fog )
			aimFar = fog.Far;
		if ( floorRegion == floor.Region || Level is 14 or 15 && !Living( Player ) ) return;
		floorRegion = floor.Region;
		foreach ( var control in Controls )
		{
			if ( !control.IsValid() || control.Source is not { Enter: true } spec || spec.RegionId != floorRegion ) continue;
			// The AT-ST dispatches this same Info after testing its triangles and ceiling.
			if ( Level == 5 && EchoBase.WalkerData?.Trigger == spec.Index ) continue;
			control.Trigger();
		}
	}

	internal void PlayerAction( LevelData.Control source, LevelData.ScriptAction action )
	{
		int arg = action.Operand;
		switch ( action.Opcode )
		{
			case 0x4869644d: // HidM / ShoM, 44E6BA and 44E998
			case 0x53686f4d:
				if ( Level is 14 or 15 )
					foreach ( var c in Controls )
						if ( c?.Source?.RegionId == arg && c.GameObject.GetComponent<ModelRenderer>( true ) is {} moving )
							moving.Enabled = action.Opcode == 0x53686f4d;
				break;
			case 0x48696465: // Hide / Show, 44E6FE and 44E9DC
			case 0x53686f77:
				if ( Level == 15 )
					foreach ( var region in Scene.GetAllComponents<GallRegion>() )
						if ( region.Region == arg && region.GameObject.GetComponent<ModelRenderer>( true ) is {} model )
							model.Enabled = action.Opcode == 0x53686f77;
				break;
			case 0x59656c6c:
				// 44EB43 sets a one-shot minimum of 350 before the x3
				// hearing radius and squared noise dispatch at 44C927.
				if ( Level == 15 && !ImperialTargets.IgnorePlayers && CombatPlayer.IsValid() ) Noise( CombatPlayer.WorldPosition, 1050 * 1050 );
				break;
			case 0x4c45424f: // LEBO, Jedi skips the easy-only hints (44E788).
				if ( arg is >= 25 and <= 29 ) break;
				MessageSlot = arg;
				MessageSeconds = 3;
				if ( Messages.IsValid() ) Messages.Play( arg );
				break;
			case 0x54656c50: // TelP arms the current floor for one player update.
				if ( !Campaign || Level is not (4 or 14) || transferRequested || !source.Transfer ||
					!Occupied( source ) ) break;
				transferRequested = true;
				exitDelay = 2; // 4497B8
				break;
			case 0x4c456e64 when Level == 15 && source.Index == 42 && action.Slot == 4:
				LevelComplete = true;
				break;
			case 0x4c456e64: // DATA05 has its own 3.5s countdown (44E87E, 4433E4).
				if ( Level != 5 || LevelComplete || exitDelay >= 0 ) break;
				PlayExitSound( "falcoff", .8f );
				PlayExitSound( "door", .5f );
				exitDelay = 3.5f;
				break;
			case 0x70534658 when Level == 14 && (arg & 255) == 0:
				PackedSound( arg );
				break;
			case 0x77534658: // wSFX, signed 11/11/10 fields
				soundCenter = new Vector3( arg >> 21, (arg << 11) >> 21, 0 ) * PcMeshes.Scale;
				soundRadius = ((arg << 22) >> 22) * PcMeshes.Scale;
				break;
			case 0x6c534658 when (arg & 255) == 0: // DATA05 sound zero, 4C5688
				StopScriptSound();
				if ( !Player.IsValid() ) break;
				var sound = SoundFile.Load( "mount://sote/sounds/atat_2.vsnd" );
				if ( sound == null || !sound.IsValid ) break;
				scriptSound = Sound.Play( new SoundEvent { Sounds = [sound], Distance = 100 * PcMeshes.Scale,
					DistanceAttenuation = true }, SoundPosition() );
				scriptSound.Pitch = ((arg >> 16) & 255) / 32f;
				scriptSound.Volume = ((arg >> 8) & 255) * (32000f / (255 * 32700));
				break;
			case 0x6b534658: StopScriptSound(); break;
		}
	}

	Vector3 SoundPosition()
	{
		var center = soundCenter.WithZ( Player.WorldPosition.z );
		var delta = Player.WorldPosition - center;
		return delta.Length <= soundRadius ? Player.WorldPosition : center + delta.Normal * soundRadius;
	}

	static void PlayExitSound( string name, float pitch )
	{
		var sound = SoundFile.Load( $"mount://sote/sounds/{name}.vsnd" );
		if ( sound != null && sound.IsValid ) Sound.Play( new SoundEvent { Sounds = [sound], UI = true } ).Pitch = pitch;
	}

	void StopScriptSound()
	{
		scriptSound?.Stop();
		scriptSound = null;
	}
}
