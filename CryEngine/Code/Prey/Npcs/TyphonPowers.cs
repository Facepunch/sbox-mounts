using System;
using System.Collections.Generic;
using System.Linq;
using Sandbox;
using Sandbox.Npcs;
using Sandbox.Npcs.Schedules;

namespace Prey;

/// <summary>
/// What sets some Typhon apart: Mimics lie in wait as things, Etheric Phantoms part into two, Weavers have a shield and
/// raise Phantoms from bodies, Telepaths take minds over, and Poltergeists aren't seen. The host decides it all.
/// </summary>
public sealed partial class Typhon
{
	/// <summary>It parted from another, and won't last.</summary>
	[Sync( SyncFlags.FromHost )] public bool Fleeting { get; private set; }

	/// <summary>Nobody sees it, other than whoever plays as it.</summary>
	[Sync( SyncFlags.FromHost ), Change( nameof( OnVeiled ) )] public bool Veiled { get; private set; }

	/// <summary>Its shield is up, and takes the next hit.</summary>
	[Sync( SyncFlags.FromHost ), Change( nameof( OnShielded ) )] public bool Shielded { get; private set; }

	/// <summary>What it does as soon as it's there, such as getting up. Host only.</summary>
	internal Move Opening { get; set; }

	/// <summary>It comes to be in the air.</summary>
	internal bool Drops { get; set; }

	/// <summary>What nobody minds: a chair, or something that isn't seen.</summary>
	const string Ignored = "prey.object";

	TimeUntil expires, nextHide, nextRaise, nextControl;

	void BeginPowers()
	{
		nextHide = Game.Random.Float( 4, 9 );
		nextRaise = Game.Random.Float( 1.5f, 3 );
		nextControl = Kind is { Machines: false } ? Game.Random.Float( 0.4f, 1 ) : Game.Random.Float( 2, 5 );
		// One that has just come of another has to wait
		if ( nextFeed )
			nextFeed = Game.Random.Float( 1.5f, 4 );
		showsUntil = 3;
		Shielded = Kind?.Shield == true;
	}

	void UpdatePowers()
	{
		if ( dying )
			return;
		if ( Fleeting && (expires || Maker?.GetComponent<Typhon>() is not { dying: false }) )
		{
			TyphonEffects.Vanish( this );
			DestroyGameObject();
			return;
		}
		Sniff();
		UpdateFlight();
		UpdateCharges();
		if ( Kind.Unseen )
			UpdateVeil();
		Duck();
		if ( Kind.Machines )
			UpdateTurrets();
		if ( IsNest )
		{
			UpdateNest();
			if ( !IsValid || dying )
				return;
		}
		if ( Kind.Shield && !Shielded && shieldBack && !Nulled )
			Shielded = true;
	}

	/// <summary>Something it would rather do now than fight or stroll, or null.</summary>
	BaseSchedule Errand( GameObject foe )
	{
		if ( Airborne || Nulled )
			return null;

		if ( WantsToFeed( foe ) is { } feeds )
			return feeds;
		if ( WantsToAmbush( foe ) is { } ambush )
			return ambush;

		if ( Kind.Mimics && WantsToHide( foe ) )
		{
			nextHide = Game.Random.Float( 6, 12 );
			var sneak = GetSchedule<TyphonSneakSchedule>();
			(sneak.Spot, sneak.Model, sneak.Tint) = PlaceToHide( foe );
			sneak.Foe = foe;
			return sneak;
		}

		if ( nextRaise && Kind.Moves.FirstOrDefault( x => x.Kind == MoveKind.Raise ) is { } raise && Rested( raise ) )
		{
			nextRaise = 2;
			if ( CanNow( raise ) && BodyNear( WorldPosition, 20 * Space.Metre ) is { } body )
			{
				// If it can't get there after all, it has other things to do first
				nextRaise = 20;
				return Cast( raise, body );
			}
		}

		// Before anything else, a Telepath sees to it that it has some around it
		if ( LacksMinds )
		{
			if ( nextControl && MindToTake() is { } other )
			{
				nextControl = 1;
				return Cast( Kind.Moves.First( x => x.Kind == MoveKind.Control ), other );
			}
		}
		else if ( nextControl && Kind.Moves.FirstOrDefault( x => x.Kind == MoveKind.Control ) is { } control && Rested( control ) )
		{
			nextControl = 2;
			if ( CanNow( control ) && MindNear( control ) is { } mind )
				return Cast( control, mind );
		}
		return null;
	}

	BaseSchedule Cast( Move move, GameObject target )
	{
		var cast = GetSchedule<TyphonCastSchedule>();
		(cast.Move, cast.Target) = (move, target);
		return cast;
	}

	/// <summary>Whether there's room for what a move makes.</summary>
	bool CanNow( Move move ) => move.Kind switch
	{
		MoveKind.Double => !Fleeting && !Made().Any( x => x.Fleeting ),
		MoveKind.Call => MimicsNear().Any(),
		MoveKind.Spawn => Playable || Made().Count( x => x.Kind.Suicidal ) <= MostCystoids / 3,
		MoveKind.Raise => !Made().Any( x => x.Kind.Rig == Rig.Phantom ) && !Scene.GetAllComponents<TyphonGenesis>().Any( x => x.Maker == this ),
		MoveKind.Control => Kind.Machines ? Scene.GetAllComponents<Robot>().Count( x => x.Master == this && x.Health > 0 ) < MostMachines : Scene.GetAllComponents<TyphonThrall>().Count( x => x.Master == this ) < MostMinds,
		_ => true,
	};

	/// <summary>Those that it let loose, which are still about.</summary>
	IEnumerable<Typhon> Made() => Scene.GetAllComponents<Typhon>().Where( x => x.Maker == GameObject && !x.dying );

	// ---- Lying in wait

	/// <summary>What there's always some of, for when there's nothing around to be.</summary>
	static readonly string[] everyday = new[] { "coffeemug01", "coffeemug01", "chair01", "chair02", "cardboardbox01", "trashcan02", "roadcone01", "recyclingbin01", "wheel01", "trashbag01", "crate01" }
		.Select( x => $"models/citizen_props/{x}.vmdl" ).ToArray();

	int landed, landsUntil = 3;
	bool fledHurt;
	float senses = 200, reach;
	TimeUntil bored;

	bool WantsToHide( GameObject foe )
	{
		if ( !nextHide || Disguise is not null )
			return false;
		if ( foe is null )
			return lastFight > 4;

		// It hits and runs, or runs when it has had enough
		bool hurt = !fledHurt && Health < MaxHealth * 0.55f;
		if ( !hurt && landed < landsUntil )
			return false;
		fledHurt |= hurt;
		landed = 0;
		landsUntil = Game.Random.Int( 2, 5 );
		return true;
	}

	static bool Suits( ModelRenderer looks, float least, float most )
		=> looks is { Enabled: true } and not SkinnedModelRenderer { Model.BoneCount: > 12 } && looks.Model is { IsError: false } model && !string.IsNullOrEmpty( model.Name )
			&& model.Bounds.Size.Length >= least && model.Bounds.Size.Length <= most;

	/// <summary>Where to go and hide, and as what: like something that's there already.</summary>
	(Vector3 Spot, string Model, Color Tint) PlaceToHide( GameObject foe )
	{
		var things = new HashSet<ModelRenderer>();
		foreach ( var found in Scene.FindInPhysics( new Sphere( WorldPosition, 12 * Space.Metre ) ) )
		{
			if ( found.GetComponentInParent<BaseNpc>() is null && found.GetComponentInParent<PlayerController>() is null
				&& (found.GetComponentInParent<ModelRenderer>() ?? found.GetComponentInChildren<ModelRenderer>()) is { } looks && Suits( looks, 6, 85 ) )
				things.Add( looks );
		}

		// Not right under the nose of whom it's running from
		float Worth( Vector3 at ) => Game.Random.Float( 0, 300 ) + (foe.IsValid() ? MathF.Min( at.Distance( foe.WorldPosition ), 500 ) + (SeenFrom( foe, at ) ? 0 : 250) : 0);
		if ( things.OrderByDescending( x => Worth( x.WorldPosition ) ).FirstOrDefault() is { } thing )
		{
			var beside = Rotation.FromYaw( Game.Random.Float( 360 ) ).Forward * (thing.Bounds.Size.WithZ( 0 ).Length * 0.5f + Game.Random.Float( 15, 45 ));
			var at = thing.WorldPosition + beside;
			return (Movement?.ProjectPoint( at ) ?? at, thing.Model.Name, thing.Tint);
		}

		var away = foe.IsValid() ? (WorldPosition - foe.WorldPosition).WithZ( 0 ).Normal : Rotation.FromYaw( Game.Random.Float( 360 ) ).Forward;
		var spots = Enumerable.Range( 0, 6 ).Select( _ => WorldPosition + Rotation.FromYaw( Game.Random.Float( -75, 75 ) ) * away * Game.Random.Float( 4, foe.IsValid() ? 13 : 8 ) * Space.Metre );
		var spot = spots.Select( x => Movement?.ProjectPoint( x ) ?? WorldPosition ).OrderByDescending( Worth ).First();
		return (spot, Game.Random.FromArray( everyday ), Color.White);
	}

	bool SeenFrom( GameObject foe, Vector3 at )
		=> !Scene.Trace.Ray( MiddleOf( foe ), at + Vector3.Up * 12 ).IgnoreGameObjectHierarchy( foe ).WithoutTags( "trigger", "npc", "player" ).IgnoreDynamic().Run().Hit;

	/// <summary>Becomes a thing. Host only.</summary>
	internal void HideAs( string model, Color tint )
	{
		TyphonBurst.Make( Scene, Middle, 40, BurstLook.Ink, "Play_Mimic_mvmt_MorphIn", TyphonDress.MorphIn );
		DisguiseTint = tint;
		Disguise = model;
		LoseSight();
		if ( Playable || !Senses.IsValid() )
			return;
		// A thing has no back to come up behind
		senses = Senses.FieldOfView;
		Senses.FieldOfView = 360;
		reach = Game.Random.Float( 2.4f, 4 );
		bored = Game.Random.Float( 50, 130 );
	}

	/// <summary>People don't mind a chair, or what they can't see. Not even those it has hurt.</summary>
	void LoseSight()
	{
		Faction = Ignored;
		foreach ( var npc in Scene.GetAllComponents<BaseNpc>() )
		{
			if ( npc is not Typhon )
				npc.ClearRelationship( GameObject );
		}
	}

	/// <summary>Back to what it is. Host only.</summary>
	void Reveal()
	{
		if ( Disguise is null )
			return;
		TyphonBurst.Make( Scene, Middle, 40, BurstLook.Ink, "Play_Mimic_Appear", TyphonDress.MorphOut );
		Disguise = null;
		Faction = Factions.Monster;
		if ( Playable )
			return;
		nextHide = Game.Random.Float( 15, 30 );
		if ( Senses.IsValid() )
			Senses.FieldOfView = senses;
	}

	/// <summary>Waits as what it became, for someone to come close. Whether it's still at it.</summary>
	internal bool Lurk()
	{
		if ( Disguise is null )
			return false;

		var prey = Senses.IsValid() ? Senses.VisibleHostiles.Where( x => IsLiveTarget( x ) && DistanceTo( x ) < reach ).OrderBy( DistanceTo ).FirstOrDefault() : null;
		if ( prey is null )
		{
			// Nobody comes: elsewhere, then
			if ( !bored )
				return true;
			Reveal();
			nextHide = Game.Random.Float( 5, 12 );
			return false;
		}

		Reveal();
		Send( prey );
		noticed.Add( prey );
		var pounce = Kind.Find( DistanceTo( prey ) > 1.2f ? "pounce" : "slash_c" );
		if ( pounce is not null )
			Do( pounce, prey );
		return false;
	}

	TimeUntil nextTwitch;
	TimeSince twitched;

	/// <summary>What a Mimic became doesn't quite hold still. On every machine.</summary>
	void UpdateShell()
	{
		if ( !shell.IsValid() || Playable )
			return;
		if ( nextTwitch )
		{
			// The first is no twitch: it has only just hidden
			if ( nextTwitch.Relative > -1 && twitched > 1 )
				GetComponent<TyphonSounds>()?.Twitch();
			nextTwitch = Game.Random.Float( 2, 5 );
			twitched = 0;
		}
		float strength = Math.Clamp( 1 - twitched / 0.28f, 0, 1 );
		shell.LocalRotation = strength <= 0 ? Rotation.Identity : Rotation.From( Game.Random.Float( -7, 7 ) * strength, Game.Random.Float( -9, 9 ) * strength, Game.Random.Float( -7, 7 ) * strength );
	}

	// ---- Two of them

	/// <summary>Leaves another like it where it stood. They slip away to either side.</summary>
	void Part( GameObject target )
	{
		TyphonBurst.Make( Scene, Middle, 1.2f * Space.Metre, BurstLook.Ether, "Play_Phantom_Etheric_Doppl_Spawn", TyphonDress.Doppelganger );
		// To its right, as far as there's room
		float radius = Kind.Radius * Space.Metre;
		var middle = WorldPosition + Vector3.Up * (radius + 18);
		var side = Scene.Trace.Sphere( radius * 0.8f, middle, middle + WorldRotation.Right * radius * 2.3f ).IgnoreGameObjectHierarchy( GameObject ).WithoutTags( "trigger", "player", "npc" ).Run();
		var beside = Below( WorldPosition + WorldRotation.Right * (side.StartedSolid ? 0 : side.Distance) );
		var made = TyphonPrefab.Create( Kind, false, new Transform( beside, WorldRotation ) );
		var other = made.GetComponent<Typhon>();
		other.Fleeting = true;
		other.expires = 10;
		other.MaxHealth = other.Health = Kind.Health * 0.25f;
		other.Opening = Kind.Find( "aside_right" );
		Belongs( other, target );
		made.NetworkSpawn();
		LeaveFog( true );
	}

	/// <summary>Tells one it let loose whose it is, and whom to go after.</summary>
	internal void Belongs( Typhon other, GameObject target )
	{
		other.Maker = GameObject;
		other.Friend = Pilot?.GameObject;
		if ( target.IsValid() )
			other.Send( target );
	}

	// ---- From the dead

	bool Reaches( Vector3 at, GameObject body )
		=> !Scene.Trace.Ray( WorldPosition + Vector3.Up * EyeHeight, at + Vector3.Up * 8 ).IgnoreGameObjectHierarchy( GameObject ).IgnoreGameObjectHierarchy( body )
			.WithoutTags( "trigger", "npc", "player", "ragdoll" ).IgnoreDynamic().Run().Hit;

	/// <summary>The nearest body that a Phantom could come of, or null.</summary>
	GameObject BodyNear( Vector3 at, float range )
	{
		GameObject best = null;
		foreach ( var physics in Scene.GetAllComponents<ModelPhysics>() )
		{
			if ( !physics.Active || physics.IsProxy || physics.Bodies.Count < 6 )
				continue;
			// Someone alive who was knocked over, or a player
			var npc = physics.GetComponentInParent<BaseNpc>();
			if ( npc is { Health: > 0 } || physics.GetComponentInParent<PlayerController>() is not null )
				continue;
			if ( physics.Model is not { } model || !model.Bones.AllBones.Any( x => x.Name.Contains( "head", StringComparison.OrdinalIgnoreCase ) ) )
				continue;
			// What's left of someone has their looks under it, and all of it is to go
			var body = npc?.GameObject ?? physics.GameObject.Root;
			var lies = TyphonGenesis.MiddleOf( body );
			float far = lies.Distance( at );
			if ( far >= range || TooLate( body, far ) || !Reaches( lies, body ) || IsSpent( body ) || Scene.GetAllComponents<TyphonGenesis>().Any( x => x.Body == body ) )
				continue;
			(best, range) = (body, far);
		}
		return best;
	}

	// ---- Minds

	const int MostMinds = 3, MostMachines = 6;

	/// <summary>With fewer than this many, that's all a Telepath is after, and how far it goes for one, in metres.</summary>
	const int LeastMinds = 2;
	const float SeeksMinds = 40;

	bool LacksMinds => !Kind.Machines && !Playable && !Nulled && Kind.Moves.Any( x => x.Kind == MoveKind.Control ) && Scene.GetAllComponents<TyphonThrall>().Count( x => x.Master == this ) < LeastMinds;

	/// <summary>Someone it still has to take before it fights anybody. It's asked for all the time, so it looks around only now and then.</summary>
	internal bool WantsMind => nextControl && LacksMinds && MindToTake() is not null;

	/// <summary>It has too few yet, and there are more to be had.</summary>
	internal bool StillGathers => LacksMinds && MindToTake() is not null;

	TimeUntil lookForMind;
	GameObject mind;

	/// <summary>One that it sees, or else the nearest that it could go to.</summary>
	GameObject MindToTake()
	{
		if ( !lookForMind && (mind is null || CanTake( mind )) )
			return mind;
		lookForMind = 0.4f;
		var near = Scene.GetAllComponents<BaseNpc>().Select( x => x.GameObject ).Where( x => x.WorldPosition.Distance( WorldPosition ) < SeeksMinds * Space.Metre && CanTake( x ) ).OrderBy( x => x.WorldPosition.Distance( WorldPosition ) ).ToArray();
		return mind = near.FirstOrDefault( Sees ) ?? near.FirstOrDefault();
	}

	/// <summary>It can't get to that one: it fights for a while, or tries another.</summary>
	internal void GivesUpMind()
	{
		nextControl = 5;
		mind = null;
	}

	/// <summary>Whether someone has a mind to take. A Technopath only wants machines, and nobody else does.</summary>
	internal bool CanTake( GameObject other )
		=> other.IsValid() && other.GetComponent<Robot>() is { } robot ? Kind.Machines && robot.CanBeTaken : !Kind.Machines && other.IsValid() && other.GetComponent<BaseNpc>() is { Health: > 0 } npc and not Typhon && npc.GetComponent<TyphonThrall>() is null && GetDisposition( other ) == Disposition.Hostile;

	GameObject MindNear( Move move )
		=> Scene.GetAllComponents<BaseNpc>().Select( x => x.GameObject ).Where( x => x.WorldPosition.Distance( WorldPosition ) < move.Far * Space.Metre && CanTake( x ) )
			.OrderBy( x => x.WorldPosition.Distance( WorldPosition ) ).FirstOrDefault( Sees );

	/// <summary>Hurts everyone around that has it in sight.</summary>
	void Shock( Move move )
	{
		float radius = move.Radius * Space.Metre;
		TyphonBurst.Make( Scene, Middle, radius * 0.5f, BurstLook.Psychic, "Play_Telepath_Psychoshock_Blast", TyphonBurst.Own );
		foreach ( var victim in Victims( Scene, Middle, radius, this ).ToArray() )
		{
			if ( !Sees( victim ) )
				continue;
			float far = Math.Clamp( MiddleOf( victim ).Distance( Middle ) / radius, 0, 1 );
			var away = (MiddleOf( victim ) - Middle).WithZ( 0 ).Normal;
			Hurt( victim, move.Damage * (1 - far * far * 0.6f), away );
			Push( victim, (away + Vector3.Up * 0.4f) * move.Push * Space.Metre );
		}
	}

	// ---- Shield

	TimeUntil shieldBack, shieldHolds;

	protected override void OnDamaging( IDamageable.DamageEvent e )
	{
		base.OnDamaging( e );
		if ( IsKnock( e ) )
		{
			e.Cancelled = true;
			return;
		}
		if ( !Kind.Shield || dying )
			return;
		if ( Shielded )
		{
			Shielded = false;
			shieldHolds = 0.25f;
			shieldBack = 7;
		}
		if ( !shieldHolds )
			e.AcceptedDamage = 0;
	}


	void OnShielded( bool before, bool after )
	{
		if ( !Ready || Kind is null || before == after )
			return;
		ShowShell( after );
		if ( Effects.IsValid() )
			Effects.Show( after ? "Weaver_ShieldStart" : "Weaver_ShieldBurst", 0, 2 );
		else if ( !after && Health > 0 )
			TyphonEffects.Here( this, BurstLook.Psychic, Kind.Height * 0.5f * Space.Metre );
		GetComponent<TyphonSounds>()?.Say( after ? "Play_Weaver_Shield_Start" : "Play_Weaver_Shield_Impact" );
	}

	// ---- Out of sight

	TimeUntil showsUntil, veilAgain, mindedUntil, nextLift;
	bool wishesToBeSeen;
	GameObject wisps;

	void UpdateVeil()
	{
		// It shows as it does something, and while it's reeling
		bool busy = current is { } move && (move.Hits.Length == 0 || animator.Age > animator.LastBegins + move.Hits[0] - 0.35f && animator.Age < animator.LastBegins + move.Hits[^1] + 0.5f);
		bool seen = busy || Nulled || Stuck || !showsUntil || Playable && (wishesToBeSeen || Pilot is null);
		if ( seen )
			mindedUntil = 2.5f;
		if ( Veiled == seen && (seen || veilAgain) )
		{
			Veiled = !seen;
			veilAgain = 0.5f;
		}

		// People go by what they last saw for a moment
		if ( Veiled && mindedUntil )
		{
			if ( Faction != Ignored )
				LoseSight();
		}
		else if ( Faction != Factions.Monster )
		{
			Faction = Factions.Monster;
		}

		if ( Playable || !nextLift )
			return;
		nextLift = 0.1f;
		LiftThings();
	}

	/// <summary>Things around it come off the ground, which gives it away.</summary>
	void LiftThings()
	{
		foreach ( var found in Scene.FindInPhysics( new Sphere( WorldPosition, 2.5f * Space.Metre ) ) )
		{
			if ( found.GetComponentInParent<Rigidbody>() is not { } body || !CanLift( body )
				|| body.GetComponentInParent<BaseNpc>() is not null || body.GetComponentInParent<PlayerController>() is not null )
				continue;
			// Not what it's throwing
			if ( body.GameObject == held || body.GetComponent<TyphonThrown>() is not null )
				continue;
			float high = WorldPosition.z + (0.7f + 0.25f * MathF.Sin( Time.Now * 1.3f + body.Mass )) * Space.Metre;
			var around = (body.WorldPosition - WorldPosition).WithZ( 0 ).Normal.Cross( Vector3.Up ) * 25;
			// Weightless, as far as that goes in a tenth of a second
			var hold = Vector3.Up * MathF.Max( -Scene.PhysicsWorld.Gravity.z, 0 ) * 0.05f;
			body.Velocity = Vector3.Lerp( body.Velocity, around.WithZ( Math.Clamp( (high - body.WorldPosition.z) * 2, -60, 60 ) ), 0.5f ) + hold;
		}
	}

	float taken;
	TimeSince sinceTaken;
	TimeUntil repelAgain;

	/// <summary>It has been hurt: it shows, and throws everyone back once it's had enough.</summary>
	void ShowHurt( float damage )
	{
		showsUntil = 0.6f;
		taken = sinceTaken > 7 ? damage : taken + damage;
		sinceTaken = 0;
		if ( taken < 15 || !repelAgain || Playable )
			return;
		taken = 0;
		repelAgain = 7;
		float radius = 6 * Space.Metre;
		TyphonBurst.Make( Scene, Middle, radius * 0.6f, BurstLook.Kinetic, "Play_Telepath_Repel", TyphonDress.Backlash );
		foreach ( var victim in Victims( Scene, Middle, radius, this ).ToArray() )
			Push( victim, ((MiddleOf( victim ) - Middle).WithZ( 0 ).Normal + Vector3.Up * 0.5f) * 8 * Space.Metre );
	}

	void OnVeiled( bool before, bool after )
	{
		if ( !Ready || before == after )
			return;
		wisps?.Destroy();
		if ( Health <= 0 )
			return;
		wisps = after ? TyphonEffects.Wisps( this ) : null;
		Fade( !after, after ? 0.7f : 0.45f );
		if ( Effects.IsValid() )
			Effects.Show( after ? "Poltergeist_Disappear" : "Poltergeist_Appear", 0, 1.5f );
		else
			TyphonEffects.Here( this, BurstLook.Ether, 30 );
		GetComponent<TyphonSounds>()?.Say( after ? "Play_Poltergeist_Dissappear" : "Play_Poltergeist_Appear" );
	}

	/// <summary>What's left of it is there for all to see.</summary>
	protected override void OnDisabled()
	{
		base.OnDisabled();
		wisps?.Destroy();
		if ( Kind?.Unseen == true && Renderer.IsValid() && Renderer.SceneObject is { } looks && looks.IsValid() )
			looks.RenderingEnabled = true;
	}

	protected override void OnPreRender()
	{
		base.OnPreRender();
		// What it's shown as before its own model is there is a white box
		if ( !Ready && Renderer.IsValid() && Renderer.SceneObject is { } box && box.IsValid() )
			box.RenderingEnabled = false;
		if ( Kind?.Unseen != true || !Renderer.IsValid() || Renderer.SceneObject is not { } looks || !looks.IsValid() )
			return;
		bool drawn = !Veiled || Fading || Health <= 0 || Pilot is { IsProxy: false };
		if ( looks.RenderingEnabled != drawn )
			looks.RenderingEnabled = drawn;
	}
}
