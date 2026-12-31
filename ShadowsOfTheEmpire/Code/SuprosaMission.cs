using Sandbox;

namespace ShadowsOfTheEmpire;

// One simulation per campaign section. Each peer owns its local mover.
public sealed class SuprosaMission : Component
{
	[Property] public int Level { get; set; }
	LevelData.SuprosaExit bank;
	SuprosaRoute route;
	SewerSurface[] controls;
	SoundHandle voice;
	public bool LevelComplete { get; private set; }
	CampaignMotion motion;
	CampaignEntries entries;
	LevelData.CityFloors floors;
	SewerSurface[] surfaces;
	PlayerController rider;
	EchoEncounter combat;
	int floor = -1;
	SuprosaCargo[] cargo;
	bool settling;
	LevelData.Flyby flight;
	GameObject ship;
	SoundHandle engine;
	float frame;
	bool launched;

	void PoseShip( float value )
	{
		if ( flight == null || !ship.IsValid() ) return;
		frame = value;
		float t = (frame - 1) / flight.Spacing;
		ship.LocalRotation = LevelData.Rig.Rotate( LevelData.Rig.BlendAngles( flight.Rig.Clips[LevelData.Move.Idle][0], t ) );
		ship.LocalPosition = LevelData.Rig.Blend( flight.Rig.Translations[LevelData.Move.Idle][0], t );
		if ( frame >= flight.Last ) { engine?.Stop(); engine = null; return; }
		if ( frame <= flight.First ) return;
		if ( engine == null )
		{
			var sound = SoundFile.Load( "mount://sote/sounds/falclp2.vsnd" );
			if ( sound != null && sound.IsValid )
				engine = Sound.Play( new SoundEvent { Sounds = [sound], MinDistance = 100 * PcMeshes.Scale,
					Distance = 500 * PcMeshes.Scale, DistanceAttenuation = true }, ship.WorldPosition );
		}
		if ( engine == null ) return;
		float elapsed = (frame - flight.First) / flight.Rate;
		engine.Position = ship.WorldPosition;
		engine.Pitch = System.MathF.Min( 2, .01f + .1f * elapsed );
		engine.Volume = System.MathF.Min( 1, .01f + 2 * elapsed );
	}

	internal void CargoHit( SuprosaCargo box, Vector3 point )
	{
		if ( !Networking.IsHost || bank == null || !combat.IsValid() ) return;
		bool broken = box.Health <= 0;
		if ( motion.IsValid() ) motion.CityValue( controls.Length + 2 * box.Index, box.Damage );
		if ( broken )
		{
			foreach ( var other in cargo )
				if ( other.Region == box.Region && other.Health > 0 ) other.Falling = settling = true;
		}
		combat.PatrolImpact( point, box.WorldPosition, broken );
	}

	void Settle()
	{
		settling = false;
		foreach ( var box in cargo )
		{
			if ( !box.Falling ) continue;
			var p = box.LocalPosition / PcMeshes.Scale;
			float ground = floors.Height( box.Region, p, surfaces );
			box.Fall( cargo, ground, Time.Delta );
			settling |= box.Falling;
			if ( motion.IsValid() ) motion.CityValue( controls.Length + 2 * box.Index + 1, box.LocalPosition.z );
		}
	}

	internal bool Linked( int dfob )
	{
		if ( bank == null || !combat.IsValid() || !combat.CombatPlayer.IsValid() ) return false;
		var source = bank.Controllers;
		if ( (uint)floor >= source.Links.Length || (uint)dfob >= source.Regions.Length ) return false;
		int owner = source.Regions[dfob];
		return owner >= 0 && System.Array.IndexOf( source.Links[floor], owner ) >= 0 &&
			(!surfaces[owner].IsValid() || !surfaces[owner].StaticHidden);
	}

	float remaining = -1;

	protected override void OnStart()
	{
		if ( Scene.IsEditor || FootLevel.For( Level )?.FreighterExit is not {} data ) return;
		bank = data;
		floors = FootLevel.For( Level ).Floors;
		surfaces = new SewerSurface[floors.Count];
		controls = new SewerSurface[data.Controllers.Specs.Length];
		if ( Level == 22 )
		{
			var level = FootLevel.For( Level );
			cargo = new SuprosaCargo[level.Cargo.Length];
			flight = level.Escape;
			ship = flight.Rig.Attach( GameObject, true )[0];
			PoseShip( flight.First );
		}
		foreach ( var obj in GameObject.Children )
		{
			if ( obj.GetComponent<SuprosaCargo>() is {} box )
			{
				cargo[box.Index] = box;
				box.Mission = this;
				box.Region = data.Controllers.Regions[box.Dfob];
				continue;
			}
			if ( obj.GetComponent<SewerSurface>() is not {} surface ) continue;
			if ( obj.GetComponent<CityPanel>() is {} panel ) controls[panel.Index] = surface;
			else surfaces[surface.Region] = surface;
		}
		foreach ( var c in data.Controllers.Specs )
		{
			if ( c.RegionId < 0 || c.Kind is 7 or 9 or 11 ) continue;
			controls[c.Index] = surfaces[c.RegionId];
			Apply( c.Index, c.Distance );
		}
		if ( !Networking.IsHost ) return;
		entries = new();
		route = new( bank ) { Effect = Receive };
		motion = CampaignMotion.Create( this, Level );
		combat = GameObject.GetComponentInChildren<EchoEncounter>();
		combat.Motion = motion;
		Publish();
	}

	internal void Use( int index, PlayerController player )
	{
		if ( !Networking.IsHost || route == null || remaining >= 0 ) return;
		if ( !route.Sequence.Use( index, Region( player ) ) ) return;
		var c = bank.Controllers.Specs[index];
		if ( c.Kind == 7 ) Cue( 45, player.EyePosition );
		else if ( c.Kind == -1 ) Cue( 23, WorldTransform.PointToWorld( controls[index].GetComponent<SewerDoor>().SoundOrigin ) );
	}

	internal void Contact( int index, PlayerController player )
	{
		if ( !Networking.IsHost || route == null || remaining >= 0 || !SewerScripts.Living( player ) ) return;
		route.Sequence.Door( false, index );
	}

	void Cue( int sample, Vector3 point )
	{
		Play( sample, point );
		if ( motion.IsValid() ) motion.FreighterCue( sample, point );
	}

	internal void Play( int sample, Vector3 point )
	{
		if ( sample == 0x23ff2000 ) EchoEncounter.PackedSound( sample );
		else if ( sample is 23 or 45 ) SewerScripts.Cue( sample == 23 ? "door" : "latch1", point );
		else if ( sample is 26 or 27 )
		{
			var file = SoundFile.Load( $"mount://sote/sounds/ilb{sample}.vsnd" );
			voice?.Stop();
			if ( file != null && file.IsValid ) voice = Sound.Play( new SoundEvent { Sounds = [file], UI = true } );
		}
	}

	internal void LoaderKilled()
	{
		if ( !Networking.IsHost || Level != 22 || route == null ) return;
		route.Sequence.Mort( 0 );
		foreach ( var troop in combat.Actors )
			if ( troop.IsValid() && !troop.Standalone && troop.Health > 0 ) troop.Health = 0;
	}

	void Receive( LevelData.ScriptAction action )
	{
		if ( Level == 22 && action.Binding.Type == 0x44666f62 && action.Opcode == 0x4d737431 )
		{
			if ( action.Binding.Index == 0 ) GameObject.GetComponentInChildren<SuprosaLoader>()?.Activate();
			else if ( action.Binding.Index == flight.ObjectIndex ) launched = true;
			return;
		}
		if ( action.Binding.Type != 0x48756d6e ) return;
		int id = action.Operand;
		switch ( action.Opcode )
		{
			case 0x70534658 when id == 0x23ff2000:
				Cue( id, default );
				break;
			case 0x48696465:
			case 0x53686f77:
				bool hidden = action.Opcode == 0x48696465;
				surfaces[id].Hidden = hidden;
				if ( motion.IsValid() ) motion.CityValue( ~id, hidden ? 1 : 0 );
				break;
			case 0x4c45424f when id is 20 or 17:
				Cue( id == 20 ? 26 : 27, default );
				break;
			case 0x4c456e64 when Level == 22 && remaining < 0:
				remaining = 2;
				break;
		}
	}

	void Apply( int index, float value )
	{
		if ( index == int.MinValue + 1 ) { LevelComplete = value != 0; return; }
		if ( index == int.MinValue ) { PoseShip( value ); return; }
		if ( index < 0 )
		{
			if ( surfaces[~index].IsValid() ) surfaces[~index].Hidden = value != 0;
			return;
		}
		if ( index >= controls.Length )
		{
			int key = index - controls.Length;
			if ( cargo == null || key / 2 >= cargo.Length ) return;
			var box = cargo[key / 2];
			if ( (key & 1) == 0 ) box.Show( (int)value );
			else box.LocalPosition = box.LocalPosition.WithZ( value );
			return;
		}
		var surface = controls[index];
		if ( !surface.IsValid() ) return;
		var c = bank.Controllers.Specs[index];
		if ( c.Kind == 7 ) surface.Pressed = value != 0;
		else surface.Pose( c, value );
	}

	void Publish()
	{
		foreach ( var c in bank.Controllers.Specs )
		{
			if ( !controls[c.Index].IsValid() ) continue;
			var state = route.Sequence.Current[c.Index];
			float value = c.Kind == 7 ? (state.State == 7 ? 1 : 0) : state.Distance;
			Apply( c.Index, value );
			if ( motion.IsValid() ) motion.CityValue( c.Index, value );
		}
	}

	internal bool Restore( NetDictionary<int, float> offsets )
	{
		if ( bank == null || Networking.IsHost ) return false;
		foreach ( var pair in offsets ) Apply( pair.Key, pair.Value );
		return true;
	}

	int Region( PlayerController player )
	{
		if ( !SewerScripts.Living( player ) || player.GetComponentInParent<BaseChair>().IsValid() ) return -1;
		// 449132 / 49EB60 retain authored region ownership during descent,
		// including ticks where the pawn has no engine ground contact.
		return floors.Find( WorldTransform.PointToLocal( player.WorldPosition ), entries.Previous( player ), surfaces );
	}

	protected override void OnFixedUpdate()
	{
		if ( bank == null ) return;
		if ( FootLevel.For( Level )?.FreighterExit != bank ) { Release(); return; }
		if ( route == null || !Networking.IsHost ) return;
		if ( settling ) Settle();
		if ( launched && frame < flight.Last )
		{
			PoseShip( System.MathF.Min( flight.Last, frame + Time.Delta * flight.Rate ) );
			if ( motion.IsValid() ) motion.CityValue( int.MinValue, frame );
		}
		if ( remaining >= 0 )
		{
			if ( (remaining -= Time.Delta) > 0 ) return;
			if ( Level == 22 && !LevelComplete )
			{
				LevelComplete = true;
				if ( motion.IsValid() ) motion.CityValue( int.MinValue + 1, 1 );
			}
			if ( CampaignTransfer.FinishFreighter( this ) ) route = null;
			else remaining = 2;
			return;
		}

		// Humn runs before Info. Reject a stale TelP even if another
		// pawn has taken the departing rider's place on the same floor.
		entries.Begin();
		floor = -1;
		int occupied = Region( rider );
		if ( route.Consume( occupied, false ) is {} transfer )
		{
			remaining = transfer.Seconds;
			entries.Clear();
			rider = null;
			return;
		}
		if ( occupied != bank.Region ) rider = null;
		foreach ( var player in Scene.GetAllComponents<PlayerController>() )
		{
			int region = player == rider ? occupied : Region( player );
			if ( player == combat.CombatPlayer ) floor = region;
			if ( region < 0 || !entries.Entered( player, region ) ) continue;
			if ( region == bank.Region )
			{
				if ( rider.IsValid() ) continue;
				rider = player;
			}
			route.Enter( region, Time.Delta );
		}
		route.Step( Time.Delta );
		Publish();
	}

	protected override void OnDestroy() => Release();

	void Release()
	{
		if ( Networking.IsHost && motion.IsValid() ) motion.GameObject.Destroy();
		motion = null;
		engine?.Stop();
		engine = null;
		if ( ship.IsValid() ) ship.Destroy();
		ship = null;
		flight = null;
		cargo = null;
		combat = null;
		entries = null;
		floors = null;
		surfaces = null;
		rider = null;
		controls = null;
		voice?.Stop();
		voice = null;
		route = null;
		bank = null;
	}
}
