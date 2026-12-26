using Sandbox;
using System;
using System.Linq;

namespace ShadowsOfTheEmpire;

internal sealed partial class LevelData
{
	// Shared for the lifetime of FootLevel's DATA25 scene bank. No level
	// bytes, native meshes, component references or mutable play state here.
	internal sealed record SewerData( Control[] Specs, int[] Relays, int[] Regions, int[][] Links, int ShotIndex, SewerContacts Contacts = null );

	internal SewerData BuildSewerScripts( GameObject world, int number )
	{
		var regions = ReadRegions();
		var specs = Controls( regions, true );
		Require( specs.Length == (number == 25 ? 56 : number == 26 ? 35 : 34) && specs.All( c => c != null ) && specs[^1].Kind == -1 );
		world.AddComponent<SewerScripts>().Level = number;
		return ScriptBank( regions, specs, number );
	}

	SewerData ScriptBank( Region[] regions, Control[] specs, int number )
	{
		var groups = ReadGroups();
		var objects = groups.Find( x => x.Type == Dfob );
		var relays = new int[objects.Count];
		var owners = new int[objects.Count];
		for ( int i = 0; i < relays.Length; ++i )
		{
			int p = objectOrigin + objects.Offset + objects.Stride * i;
			int link = Big( p + 152 );
			int region = Big( p + 92 );
			owners[i] = region == 0 ? -1 : Big( Payload( region, 52 ) - 4 );
			Require( owners[i] >= -1 && owners[i] < regions.Length );
			var target = Resolve( groups, link );
			Require( link == 0 || target.Type == 0x496e666f );
			relays[i] = link == 0 ? -1 : target.Index;
		}
		var shot = specs.SingleOrDefault( c => c.Kind == 7 &&
			(Big( Payload( Big( objectOrigin + regions[c.RegionId].Value( 20 ) + 96 ), 52 ) + 12 ) & 0x8000) != 0 );
		return new SewerData( specs, relays, owners, regions.Select( r => r.Links ).ToArray(), shot?.Index ?? -1, number == 25 ? ReadContacts( regions, specs ) : null );
	}
}

// One scheduler per world. 410A20 visits Info in bank order, including
// later receivers on the same pass. Earlier receivers wait for the next pass.
internal sealed class SewerSequence
{
	internal sealed class Cursor( LevelData.Control c )
	{
		internal int State = c.State, Slot = c.Slot;
		internal bool Locked = c.Locked;
		internal float Distance = c.Distance, Wait = c.Wait, Speed = c.Speed;
	}
	readonly LevelData.SewerData bank;
	readonly Action<LevelData.ScriptAction> effect;
	readonly bool[] dead;
	internal readonly Cursor[] Current;
	internal SewerSequence( LevelData.SewerData data, Action<LevelData.ScriptAction> send )
	{
		bank = data;
		effect = send;
		dead = new bool[data.Relays.Length];
		Current = data.Specs.Select( c => new Cursor( c ) ).ToArray();
	}

	internal void Mort( int dfob )
	{
		if ( (uint)dfob >= dead.Length || dead[dfob] || bank.Relays[dfob] < 0 ) return;
		dead[dfob] = true;
		Trigger( bank.Relays[dfob] );
	}

	// 45B3F0, 45AC1F and 4557AF each notify the same relay.
	// The phase transition is one-shot, the Dfob remains alive.
	internal void PhaseMort( int dfob )
	{
		if ( (uint)dfob < dead.Length && bank.Relays[dfob] >= 0 ) Trigger( bank.Relays[dfob] );
	}

	internal void Enter( int region, float dt = 0 )
	{
		foreach ( var c in bank.Specs )
		{
			if ( !c.Enter || c.RegionId != region || Current[c.Index].Locked ) continue;
			if ( c.Kind == 9 ) Dispatch( c.Index, dt );
			else Trigger( c.Index );
		}
	}

	void Trigger( int i )
	{
		var s = Current[i];
		if ( !s.Locked && s.State == 0 ) Select( i, s.Slot + 1 );
	}

	// 49E380 walks tag 7 of the actual player region. 40276F instead
	// uses the projectile's hit region. R107 must never accept Use.
	internal bool Use( int i, int from )
	{
		var c = bank.Specs[i];
		if ( (uint)from >= bank.Links.Length || Array.IndexOf( bank.Links[from], c.RegionId ) < 0 ||
			i == bank.ShotIndex || Current[i].Locked ) return false;
		if ( c.Kind == 7 ) return Press( i );
		if ( !c.Nudge ) return false;
		if ( c.Kind == -1 ) return Door( true, i );
		// 47C650. DATA25's only moving Info nudge is 54. Its
		// newly set 0x10000 flag prevents reversal at 47C81B.
		if ( Current[i].State != 0 ) return false;
		Trigger( i );
		return true;
	}

	internal bool Door( bool nudge, int index = -1 )
	{
		var door = index < 0 ? Current[^1] : Current[index];
		if ( door.State == 1 || !nudge && door.State != 3 ) return false;
		door.State = 1;
		return true;
	}

	internal bool Shot( int i ) => i == bank.ShotIndex && Press( i );

	bool Press( int i )
	{
		var s = Current[i];
		// A second callback in state 8 is already queued. A new hit
		// during state 11 restarts the two-pass delay at 47C579.
		if ( s.Locked || s.State is not (4 or 11) || bank.Specs[i].Kind != 7 ) return false;
		s.State = 8;
		return true;
	}

	// 47B1B0 compares slot and target before wrapping. Equal coordinates
	// at different slots still schedule a real arrival and its actions.
	void Select( int i, int slot )
	{
		var c = bank.Specs[i];
		var s = Current[i];
		if ( slot == s.Slot && c.Stops[slot] == s.Distance ) { Hold( i ); return; }
		s.Slot = slot < c.Stops.Length ? slot : 0;
		s.State = c.Stops[s.Slot] < s.Distance ? 3 : 2;
	}

	void Hold( int i )
	{
		var s = Current[i];
		float wait = bank.Specs[i].Waits[s.Slot];
		s.State = wait == -1 ? 0 : wait < 0 ? -1 : 1;
		if ( s.State == 1 ) s.Wait = wait;
	}

	void Dispatch( int source, float dt )
	{
		foreach ( var action in bank.Specs[source].Actions )
		{
			if ( action.Slot != Current[source].Slot ) continue;
			if ( action.Binding.Type != 0x496e666f ) { effect( action ); continue; }
			int i = action.Binding.Index;
			var s = Current[i];
			switch ( action.Opcode )
			{
				case 0x53706443: s.Speed = BitConverter.Int32BitsToSingle( action.Operand ); break;
				case 0x4d737430: s.Locked = true; break;
				case 0x4d737431: s.Locked = false; break;
				case 0x52536574: // RSet. The inner update retains its own lock check.
					Select( i, action.Operand );
					Advance( i, dt, 100000 );
					break;
				case 0x47746f50 when !s.Locked: Select( i, s.Slot == 0 ? bank.Specs[i].Stops.Length - 1 : s.Slot - 1 ); break;
				case 0x47746f4e when !s.Locked: Select( i, s.Slot + 1 ); break;
				case 0x47746f53 when !s.Locked: Select( i, action.Operand ); break;
				case 0x54726967: Trigger( i ); break;
				case 0x446f6e65 when !s.Locked && bank.Specs[i].Kind == 7: s.State = 4; break;
			}
		}
	}

	internal void Step( float dt )
	{
		foreach ( var c in bank.Specs ) Advance( c.Index, dt, Current[c.Index].Speed );
	}

	void Advance( int i, float dt, float speed )
	{
		var c = bank.Specs[i];
		var s = Current[i];
		if ( s.Locked || s.State <= 0 || c.Kind == 9 ) return;
		if ( c.Kind == -1 )
		{
			if ( s.State == 1 && s.Distance > 8 ) { s.State = 2; s.Wait = 3; }
			else if ( s.State == 1 ) s.Distance += speed * dt;
			else if ( s.State == 2 && (s.Wait -= dt) <= 0 ) s.State = 3;
			else if ( s.State == 3 && (s.Distance -= speed * dt) < 0 ) { s.Distance = 0; s.State = 0; }
			return;
		}
		if ( c.Kind == 7 )
		{
			if ( s.State == 8 ) s.State = 11;
			else if ( s.State == 11 ) { s.State = 7; Dispatch( i, dt ); }
			return;
		}
		if ( c.Stops.Length == 0 ) { s.Distance += dt * speed; return; }
		// 47B437 clears EDI on a zero-speed arrival. 47B5D9 loops
		// through subsequent zero waits in this same Info pass.
		while ( s.State is 2 or 3 )
		{
			float goal = c.Stops[s.Slot];
			s.Distance += (s.State == 2 ? speed : -speed) * dt;
			if ( speed == 0 || (s.State == 2 ? s.Distance > goal : s.Distance < goal) )
			{
				Dispatch( i, dt );
				s.Distance = goal;
				Hold( i );
				if ( speed == 0 && s.State == 1 && s.Wait == 0 )
				{
					Select( i, s.Slot + 1 );
					continue;
				}
			}
			break;
		}
		if ( s.State == 1 && (s.Wait -= dt) < 0 ) Select( i, s.Slot + 1 );
	}
}

public sealed class SewerScripts : Component
{
	[Property] public int Level { get; set; } = 25;
	SewerSequence sequence;
	EchoEncounter combat;
	internal CampaignMotion Presentation => combat.IsValid() ? combat.Motion : null;
	LevelData.SewerData bank;
	SewerSurface[] surfaces, panels;
	LevelData.CityFloors floors;
	bool transferPending;
	CampaignEntries entries;
	PlayerController palaceRider;

	void StepExitRegions()
	{
		if ( Level is not (25 or 26) || exit >= 0 || LevelComplete ) return;
		int end = Level == 25 ? 148 : 122;
		(entries ??= new()).Begin();
		foreach ( var pc in Scene.GetAllComponents<PlayerController>() )
		{
			if ( !Living( pc ) || pc.GetComponentInParent<BaseChair>().IsValid() ) continue;
			int previous = entries.Previous( pc );
			int region = pc == player ? floor : RegionOf( pc, previous );
			if ( !entries.Entered( pc, region ) || region != end ) continue;
			// 49EDE9 sends Entr. DATA25 Info 52 and DATA26 Info 11
			// still dispatch through the ordinary ordered script pass.
			if ( Level == 26 ) palaceRider = pc;
			sequence.Enter( region, Time.Delta );
		}
	}
	SewerBlock[] blocks;
	SewerWater water;
	internal int PlayerRegion => Living( player ) ? floor : -1;

	// 49F08B walks tag 7 and skips hidden static regions before walking
	// tag 23 Dfobs. The current +92 owner can be null for parked objects.
	internal bool Linked( int dfob )
	{
		if ( bank == null || (uint)PlayerRegion >= bank.Links.Length || (uint)dfob >= bank.Regions.Length ) return false;
		int owner = bank.Regions[dfob];
		if ( owner < 0 || Array.IndexOf( bank.Links[floor], owner ) < 0 ) return false;
		return !surfaces[owner].IsValid() || !surfaces[owner].StaticHidden;
	}

	PlayerController player;
	int floor = -1;
	bool fieldHint;
	float exit = -1;
	SoundHandle voice;
	public bool LevelComplete { get; private set; }

	internal static bool Living( PlayerController p ) => p.IsValid() && p.Active &&
		p.GameObject.GetComponentInParent<IDamageable>() is { Health: > 0 };

	protected override void OnStart()
	{
		if ( Scene.IsEditor || FootLevel.For( Level ) is not {} loader || loader.Scripts is not {} source ) return;
		floors = Level == 25 ? null : loader.Floors;
		surfaces = new SewerSurface[source.Links.Length];
		panels = new SewerSurface[source.Specs.Length];
		foreach ( var obj in GameObject.Children )
		{
			if ( obj.GetComponent<SewerSurface>() is not {} surface ) continue;
			if ( obj.GetComponent<CityPanel>() is {} panel ) panels[panel.Index] = surface;
			else surfaces[surface.Region] = surface;
		}
		bank = source;
		combat = GameObject.GetComponentsInChildren<EchoEncounter>().FirstOrDefault( c => c.Level == Level );
		blocks = GameObject.GetComponentsInChildren<SewerBlock>( true ).ToArray();
		foreach ( var block in blocks ) block.Combat = combat;
		if ( !Networking.IsHost ) return;
		sequence = new SewerSequence( source, Receive );
		water = GetComponent<SewerWater>();
		Publish();
	}

	internal bool RotorActive( int index ) => sequence != null && !sequence.Current[index].Locked;

	internal void Mort( int dfob )
	{
		if ( Networking.IsHost ) sequence?.Mort( dfob );
	}

	internal void PhaseMort( int dfob )
	{
		if ( Networking.IsHost && Level == 27 && dfob == 41 ) sequence?.PhaseMort( dfob );
	}

	internal void Shot( CityPanel panel, PlayerController owner )
	{
		if ( Networking.IsHost && Living( owner ) && sequence?.Shot( panel.Index ) == true )
			Cue( "latch1", owner.EyePosition );
	}

	internal void Use( int index, PlayerController owner )
	{
		if ( !Networking.IsHost || sequence == null || !Living( owner ) ) return;
		int from = RegionOf( owner, owner == player ? floor : -1 );
		if ( !sequence.Use( index, from ) ) return;
		var c = bank.Specs[index];
		if ( c.Kind == 7 ) Cue( "latch1", owner.EyePosition );
		if ( c.Kind == -1 )
		{
			var door = surfaces[c.RegionId].GetComponent<SewerDoor>();
			var at = WorldTransform.PointToWorld( door.SoundOrigin );
			Cue( "door", at );
			GameObject.GetComponentsInChildren<EchoEncounter>().FirstOrDefault()?.Noise( at, 2500 );
		}
	}

	internal void Contact( PlayerController owner, int index )
	{
		if ( Networking.IsHost && Living( owner ) ) sequence?.Door( false, index );
	}

	internal int RegionOf( PlayerController owner, int previous )
	{
		if ( floors != null )
			return floors.Find( WorldTransform.PointToLocal( owner.WorldPosition ), previous, surfaces );
		if ( owner.GroundObject.IsValid() && owner.GroundObject.GetComponent<EchoFloor>() is {} ground )
			return ground.Region;
		if ( water.IsValid() && water.TryView( owner, out int current, out _ ) ) return current;
		return previous;
	}

	internal static void Cue( string name, Vector3 at )
	{
		var file = SoundFile.Load( $"mount://sote/sounds/{name}.vsnd" );
		if ( file != null && file.IsValid ) Sound.Play( new SoundEvent { Sounds = [file] }, at );
	}

	public bool JetFault { get; private set; }
	internal void XJet()
	{
		if ( Level != 27 || !Networking.IsHost ) return;
		JetFault = true;
		if ( combat.IsValid() && combat.Motion.IsValid() )
		{
			combat.Motion.JetFault = true;
			combat.Motion.FaultCue();
		}
		AnnounceFault();
	}

	internal void AnnounceFault()
	{
		foreach ( var pack in Scene.GetAllComponents<Jetpack>() )
			if ( !pack.IsProxy ) pack.FaultUntil = Time.Now + 10;
	}

	protected override void OnUpdate()
	{
		if ( !Networking.IsHost && combat.IsValid() && combat.Motion.IsValid() ) JetFault = combat.Motion.JetFault;
		if ( !JetFault ) return;
		foreach ( var pack in Scene.GetAllComponents<Jetpack>() )
			if ( !pack.IsProxy ) pack.Malfunction = true;
	}

	internal void Complete()
	{
		if ( Networking.IsHost && exit < 0 && !LevelComplete ) exit = 2;
	}

	void Receive( LevelData.ScriptAction action )
	{
		if ( action.Binding.Type == 0x44666f62 )
		{
			if ( action.Linked.Type == 0x426c6f6b )
			{
				foreach ( var block in blocks )
					if ( block.IsValid() && block.Dfob == action.Binding.Index ) block.Signal( action.Opcode );
			}
			else if ( Level == 27 && action.Binding.Index == 41 && action.Opcode == 0x4d737431 )
				GameObject.GetComponentsInChildren<PalaceGladiator>().Single().Activate();
			else GetComponent<SewerCreatures>()?.Signal( action.Binding.Index, action.Opcode );
			return;
		}
		int arg = action.Operand;
		switch ( action.Opcode )
		{
			case 0x48696465:
			case 0x4869644d:
			case 0x53686f77:
				surfaces[arg].Hidden = action.Opcode != 0x53686f77;
				if ( combat.IsValid() && combat.Motion.IsValid() )
					combat.Motion.CityValue( ~arg, surfaces[arg].Hidden ? 1 : 0 );
				break;
			case 0x4c456e64: Complete(); break;
			case 0x54656c50:
				if ( Level == 26 ) transferPending = true;
				break;
			case 0x4c45424f:
				// Only LEBO 8 uses the one-shot latch at 6F0318.
				if ( arg == 8 && fieldHint ) return;
				if ( arg == 8 ) fieldHint = true;
				int id = arg switch { 4 => 38, 1 => 39, 8 => 40, 7 => 41, 13 => 44, _ => -1 };
				if ( id < 0 ) return;
				var file = SoundFile.Load( $"mount://sote/sounds/ilb{id}.vsnd" );
				voice?.Stop();
				if ( file != null && file.IsValid ) voice = Sound.Play( new SoundEvent { Sounds = [file], UI = true } );
				break;
		}
	}

	internal bool Restore( NetDictionary<int, float> values )
	{
		if ( bank == null || Networking.IsHost ) return false;
		foreach ( var pair in values )
		{
			if ( pair.Key < 0 )
			{
				var target = surfaces[~pair.Key];
				if ( target.IsValid() ) target.Hidden = pair.Value != 0;
				continue;
			}
			var c = bank.Specs[pair.Key];
			var surface = c.Kind == 7 ? panels[c.Index] : surfaces[c.RegionId];
			if ( !surface.IsValid() ) continue;
			if ( c.Kind == 7 ) surface.Pressed = pair.Value != 0;
			else surface.Pose( c, pair.Value );
		}
		return true;
	}

	void Publish()
	{
		var motion = combat.IsValid() ? combat.Motion : null;
		foreach ( var c in bank.Specs )
		{
			if ( c.RegionId < 0 || c.Kind == 9 ) continue;
			var surface = c.Kind == 7 ? panels[c.Index] : surfaces[c.RegionId];
			if ( !surface.IsValid() ) continue;
			var s = sequence.Current[c.Index];
			// 47C240 / 47C294. Both 8 and 11 still select frame zero.
			if ( c.Kind == 7 ) surface.Pressed = s.State == 7;
			else surface.Pose( c, s.Distance );
			if ( motion.IsValid() ) motion.CityValue( c.Index, c.Kind == 7 ? (surface.Pressed ? 1 : 0) : s.Distance );
		}
	}

	protected override void OnFixedUpdate()
	{
		if ( sequence == null || !Networking.IsHost ) return;
		if ( FootLevel.For( Level )?.Scripts != bank ) { Release(); return; }
		if ( !Living( player ) )
		{
			floor = -1;
			player = Scene.GetAllComponents<PlayerController>().FirstOrDefault( Living );
		}
		// 44EAF0 posts TelP. Humn 449448 consumes it on the next pass
		// against the occupied region and clears it even after departure.
		if ( transferPending )
		{
			transferPending = false;
			if ( Living( palaceRider ) && !palaceRider.GetComponentInParent<BaseChair>().IsValid() &&
				RegionOf( palaceRider, 122 ) == 122 ) Complete();
			palaceRider = null;
		}
		if ( exit >= 0 && (exit -= Time.Delta) < 0 )
		{
			LevelComplete = true;
			if ( Level is 25 or 26 && !CampaignTransfer.FinishCity( this ) ) exit = 2;
			return;
		}
		if ( player.IsValid() )
		{
			int region = RegionOf( player, floor );
			if ( region != floor && (uint)region < bank.Links.Length )
			{
				floor = region;
				if ( !(Level == 25 && floor == 148 || Level == 26 && floor == 122) ) sequence.Enter( floor, Time.Delta );
			}
			foreach ( var block in blocks )
				if ( block.IsValid() ) block.Advance( player.WorldPosition, Time.Delta, Linked( block.Dfob ) );
		}
		StepExitRegions();
		int firstDoor = Level == 27 ? 29 : bank.Specs.Length - 1;
		int closing = 0;
		for ( int i = firstDoor; i < bank.Specs.Length; ++i )
			if ( sequence.Current[i].State == 2 ) closing |= 1 << (i - firstDoor);
		sequence.Step( Time.Delta );
		for ( int i = firstDoor; i < bank.Specs.Length; ++i )
			if ( (closing & (1 << (i - firstDoor))) != 0 && sequence.Current[i].State == 3 )
				Cue( "door", WorldTransform.PointToWorld( surfaces[bank.Specs[i].RegionId].GetComponent<SewerDoor>().SoundOrigin ) );
		Publish();
	}

	protected override void OnDestroy() => Release();

	void Release()
	{
		if ( JetFault )
			foreach ( var pack in Scene.GetAllComponents<Jetpack>() ) pack.Malfunction = false;
		voice?.Stop();
		voice = null;
		player = palaceRider = null;
		entries?.Clear();
		combat = null;
		bank = null;
		sequence = null;
		surfaces = panels = null;
		floors = null;
		blocks = null;
		water = null;
	}
}

// A movable surface has an EchoFloor, a panel has CityPanel, and the
// remaining six are the initial hidden static groups. Host poses are local.
public sealed class SewerSurface : Component
{
	[Property] public int Region { get; set; }
	public bool Hidden { get; set; }
	public bool Pressed { get; set; }
	Vector3 Placement;
	Rotation Orientation = Rotation.Identity;
	ModelRenderer renderer;
	CityPanel panel;
	bool moving;
	internal bool StaticHidden => Hidden && !moving;

	protected override void OnStart()
	{
		renderer = GameObject.GetComponent<ModelRenderer>( true );
		panel = GetComponent<CityPanel>();
		moving = GetComponent<EchoFloor>().IsValid();
		if ( !moving && !panel.IsValid() ) Hidden = true;
	}

	internal void Pose( LevelData.Control c, float distance )
	{
		if ( c.Kind is 0 or 1 )
		{
			Orientation = Rotation.FromAxis( c.Axis, distance );
			Placement = (c.Pivot + Orientation * (c.Position - c.Pivot)) * PcMeshes.Scale;
		}
		else Placement = (c.Position + c.Axis * distance) * PcMeshes.Scale;
		if ( LocalRotation != Orientation ) LocalRotation = Orientation;
		if ( LocalPosition != Placement ) LocalPosition = Placement;
	}

	protected override void OnUpdate()
	{
		if ( !renderer.IsValid() ) return;
		if ( renderer.Enabled == Hidden ) renderer.Enabled = !Hidden;
		if ( panel.IsValid() )
		{
			var model = Pressed ? panel.Pressed : panel.Rest;
			if ( renderer.Model != model ) renderer.Model = model;
		}
	}
}

public sealed class SewerShot : Component, Component.IDamageable
{
	public float Health => 1;
	public float MaxHealth => 1;
	void IDamageable.OnDamage( in DamageInfo hit )
	{
		if ( !Networking.IsHost || !hit.Attacker.IsValid() ||
			hit.Attacker.GetComponentInParent<Sandbox.Npcs.BaseNpc>().IsValid() ) return;
		var player = hit.Attacker.GetComponentInParent<PlayerController>();
		if ( !player.IsValid() && hit.Weapon.IsValid() ) player = hit.Weapon.GetComponentInParent<PlayerController>();
		if ( SewerScripts.Living( player ) )
			GameObject.GetComponentInParent<SewerScripts>()?.Shot( GetComponent<CityPanel>(), player );
	}
}

public sealed class SewerUse : Component, Component.IPressable
{
	[Property] public GameObject Panel { get; set; }
	GameObject Receiver => Panel.IsValid() ? Panel : GameObject;
	[Property] public Vector3 A { get; set; }
	[Property] public Vector3 B { get; set; }
	[Property] public Vector3 NormalA { get; set; }
	[Property] public Vector3 NormalB { get; set; }
	internal static bool InReach( PlayerController player, GameObject target, GameObject sheet = null )
	{
		if ( !SewerScripts.Living( player ) ) return false;
		var eye = player.EyePosition;
		var ray = player.Scene.Trace.Ray( eye, eye + player.EyeTransform.ForwardRay.Forward * (5 * PcMeshes.Scale) )
			.IgnoreGameObjectHierarchy( player.GameObject );
		if ( sheet.IsValid() ) ray = ray.IgnoreGameObjectHierarchy( sheet );
		var trace = ray.Run();
		if ( !trace.Hit || trace.StartedSolid || trace.GameObject != target ) return false;
		if ( target.GetComponent<SewerUse>() is not {} input ) return true; // Door nudge
		// Use is one-sided on both tag 18 faces. A physics engine may
		// flip its reported normal toward the ray, so use the source plane.
		var point = target.WorldTransform.PointToLocal( trace.EndPosition );
		var a = MathF.Abs( (point - input.A).Dot( input.NormalA ) );
		var b = MathF.Abs( (point - input.B).Dot( input.NormalB ) );
		var normal = target.WorldRotation * (a < b ? input.NormalA : input.NormalB);
		return normal.Dot( player.EyeTransform.ForwardRay.Forward ) < 0;
	}
	bool IPressable.CanPress( IPressable.Event e ) => e.Source.IsValid() &&
		InReach( e.Source.GetComponentInParent<PlayerController>(), Receiver, Panel.IsValid() ? GameObject : null );
	bool IPressable.Press( IPressable.Event e )
	{
		if ( Networking.IsHost && e.Source.IsValid() )
		{
			var player = e.Source.GetComponentInParent<PlayerController>();
			if ( InReach( player, Receiver, Panel.IsValid() ? GameObject : null ) )
			{
				int index = Receiver.GetComponent<CityPanel>().Index;
				if ( GameObject.GetComponentInParent<SuprosaMission>() is {} mission ) mission.Use( index, player );
				else GameObject.GetComponentInParent<SewerScripts>()?.Use( index, player );
			}
		}
		return false;
	}
}

public sealed class SewerDoor : Component, Component.IPressable, Component.ICollisionListener
{
	[Property] public int Index { get; set; }
	[Property] public Vector3 SoundOrigin { get; set; }
	[Property] public bool Reopen { get; set; }
	bool IPressable.CanPress( IPressable.Event e ) => e.Source.IsValid() &&
		SewerUse.InReach( e.Source.GetComponentInParent<PlayerController>(), GameObject );
	bool IPressable.Press( IPressable.Event e )
	{
		if ( Networking.IsHost && e.Source.IsValid() )
		{
			var player = e.Source.GetComponentInParent<PlayerController>();
			if ( SewerUse.InReach( player, GameObject ) )
			{
				if ( GameObject.GetComponentInParent<SuprosaMission>() is {} mission ) mission.Use( Index, player );
				else GameObject.GetComponentInParent<SewerScripts>()?.Use( Index, player );
			}
		}
		return false;
	}
	void ICollisionListener.OnCollisionStart( Collision collision ) => Contact( collision );
	void ICollisionListener.OnCollisionUpdate( Collision collision ) => Contact( collision );
	void Contact( Collision collision )
	{
		var other = collision.Other.GameObject;
		if ( Reopen && Networking.IsHost && other.IsValid() )
		{
			var player = other.GetComponentInParent<PlayerController>();
			if ( GameObject.GetComponentInParent<SuprosaMission>() is {} mission ) mission.Contact( Index, player );
			else GameObject.GetComponentInParent<SewerScripts>()?.Contact( player, Index );
		}
	}
}
