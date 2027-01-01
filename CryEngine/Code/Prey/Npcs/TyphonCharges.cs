using System;
using System.Collections.Generic;
using System.Linq;
using Sandbox;
using Sandbox.Npcs;
using Prey.Maps;

namespace Prey;

/// <summary>
/// Fire, lightning and ether that some Phantoms give off: a Thermal flares up when someone comes close, a Voltaic's lightning
/// jumps to whatever is near, an Etheric leaves fog behind, and the first two set the Mimics around them alight. The host
/// decides it all.
/// </summary>
public sealed partial class Typhon
{
	/// <summary>What it's full of for a while, as an <see cref="Aura"/>.</summary>
	[Sync( SyncFlags.FromHost ), Change( nameof( OnCharged ) )] public int Charged { get; private set; }

	internal Aura Charge => (Aura)Charged;

	/// <summary>How far a call goes.</summary>
	const float Calls = 15 * Space.Metre;

	/// <summary>How close someone is to a Thermal when it flares up, and how far a Voltaic's lightning jumps, in metres.</summary>
	const float Flares = 5.5f, Jumps = 6;
	const int MostFog = 5;

	TimeUntil chargeEnds, nextFlare, nextLook, nextArc, nextFog;

	/// <summary>Sets it alight, or has lightning go through it. Host only.</summary>
	internal void Ignite( Aura what, float lasts )
	{
		if ( dying || !Ready )
			return;
		chargeEnds = lasts;
		Charged = (int)what;
	}

	void UpdateCharges()
	{
		// Foam puts a Mimic out
		if ( Charged != 0 && (chargeEnds || Kind.Mimics && Stuck && Charge == Aura.Fire) )
			Charged = 0;
		if ( Kind.Aura == Aura.None || Kind.Rig != Rig.Phantom || Nulled || Playable && Pilot is null )
			return;

		if ( Kind.Aura == Aura.Fire && Charged == 0 && nextFlare && nextLook )
		{
			nextLook = 0.25f;
			if ( Stuck || Victims( Scene, Middle, Flares * Space.Metre, this ).Any( x => IsSomeone( x ) && Minds( x ) ) )
			{
				Ignite( Aura.Fire, 7 );
				nextFlare = 7 + Game.Random.Float( 1.5f, 2.75f );
			}
		}

		if ( Kind.Aura == Aura.Electric && nextArc )
		{
			nextArc = 1;
			int left = 4;
			foreach ( var victim in Victims( Scene, Middle, Jumps * Space.Metre, this ).OrderBy( x => x.WorldPosition.Distance( WorldPosition ) ).ToArray() )
			{
				if ( !Minds( victim ) || !Sees( victim ) )
					continue;
				var at = MiddleOf( victim );
				Arc( ArcsFrom(), at );
				Hurt( victim, 4, (at - Middle).Normal );
				StunRobot( victim );
				if ( --left == 0 )
					break;
			}
		}

		if ( Kind.Aura == Aura.Ether && !Fleeting && nextFog && Mood == TyphonMood.Combat )
		{
			nextFog = 0.4f;
			if ( LeaveFog( false ) )
				nextFog = 2;
		}
	}

	/// <summary>
	/// Whether what it gives off all by itself is to hurt somebody. A player's Typhon can turn on others, but those that leave it
	/// alone aren't to burn just for being near it.
	/// </summary>
	internal bool Minds( GameObject other ) => !Playable || other.GetComponent<Typhon>() is not { } typhon || typhon.IsFoe( this );

	/// <summary>Whether it's a person, a robot or a Typhon, and not a thing that can be broken.</summary>
	static bool IsSomeone( GameObject other ) => other.GetComponent<BaseNpc>() is not null || other.GetComponent<PlayerController>() is not null;

	Vector3 ArcsFrom() => WorldPosition + Vector3.Up * (1.2f + Game.Random.Float( -0.5f, 0.6f )) * Space.Metre + Vector3.Random.WithZ( 0 ) * 8;

	/// <summary>Lightning, from it to something.</summary>
	[Rpc.Broadcast( NetFlags.HostOnly | NetFlags.Unreliable )]
	void Arc( Vector3 from, Vector3 to )
	{
		RobotEffects.Bolt( Scene, from, to );
		TyphonSpot.Leave( Scene, to, new[] { "Play_Phantom_Voltaic_BodySparks" } );
	}

	/// <summary>Leaves some fog where it is, unless there's some already.</summary>
	bool LeaveFog( bool large )
	{
		var about = Scene.GetAllComponents<TyphonFog>().ToArray();
		if ( about.Count( x => x.Maker == this ) >= MostFog || about.Any( x => x.WorldPosition.Distance( WorldPosition ) < (large || x.Large ? 4 : 2.5f) * Space.Metre ) )
			return false;
		TyphonFog.Make( this, Below( WorldPosition ), large );
		return true;
	}

	// ---- Mimics

	/// <summary>Those that a Phantom could set alight from where it is.</summary>
	IEnumerable<Typhon> MimicsNear() => Scene.GetAllComponents<Typhon>().Where( x => x.Kind?.Mimics == true && !x.dying && x.Ready && x.Charged == 0 && !x.IsFoe( this ) && (Playable || !IsFoe( x ))
		&& MathF.Abs( x.WorldPosition.z - WorldPosition.z ) < 3 * Space.Metre && x.WorldPosition.Distance( WorldPosition ) < Calls );

	/// <summary>Calls the Mimics around, and fills them with what it's full of itself.</summary>
	void Call()
	{
		var foe = Target.IsValid() ? Target : Playable ? null : FindTarget();
		foreach ( var mimic in MimicsNear().ToArray() )
		{
			mimic.Reveal();
			mimic.Ignite( Kind.Aura, 10 );
			if ( foe.IsValid() && !mimic.Playable )
			{
				mimic.Send( foe );
				if ( mimic.Action is null )
					mimic.EndCurrentSchedule();
			}
		}
		if ( Kind.Aura == Aura.Fire )
			Ignite( Aura.Fire, 7 );
	}

	void OnCharged( int before, int after )
	{
		if ( !Ready || before == after )
			return;
		TyphonEffects.AddAura( this );
		if ( Effects.IsValid() )
		{
			foreach ( var old in new[] { TyphonDress.MimicFire, TyphonDress.MimicSparks } )
				Effects.Shed( old );
			if ( Kind.Mimics && after != 0 )
				Effects.Wear( Charge == Aura.Fire ? TyphonDress.MimicFire : TyphonDress.MimicSparks );
			else if ( after != 0 )
				Effects.Show( TyphonDress.Flare, 0, 7, () => IsValid && !dying && Charged == after );
		}
		if ( GetComponent<TyphonSounds>() is not { } sounds )
			return;
		if ( Charge == Aura.Fire )
		{
			sounds.Say( Kind.Mimics ? "Play_Phantom_IgniteMimics_WarmUp" : "Play_Phantom_Thermal_Aura_Cast" );
			sounds.Say( Burns );
		}
		else if ( Charge == Aura.Electric )
			sounds.Say( "Play_Phantom_Voltaic_BodySparks" );
		if ( before == (int)Aura.Fire )
			sounds.Hush( Burns );
	}

	const string Burns = "Play_Phantom_ThermalAura_BurnLP";
}

/// <summary>What an Etheric Phantom leaves behind, which hurts whoever is in it. Seen on every machine.</summary>
public sealed class TyphonFog : Component
{
	[Sync( SyncFlags.FromHost )] public bool Large { get; set; }
	internal Typhon Maker { get; private set; }

	float Lasts => Large ? 10 : 7;
	TimeSince age;
	TimeUntil next;

	internal static void Make( Typhon maker, Vector3 at, bool large )
	{
		var go = maker.Scene.CreateObject( true );
		go.Name = "Etheric fog";
		go.Flags |= GameObjectFlags.NotSaved;
		go.WorldPosition = at;
		var fog = go.AddComponent<TyphonFog>();
		(fog.Maker, fog.Large) = (maker, large);
		go.NetworkSpawn();
	}

	protected override void OnStart()
	{
		age = 0;
		next = 0.6f;
		if ( Application.IsDedicatedServer )
			return;
		var up = new Transform( WorldPosition, Rotation.LookAt( Vector3.Up ) );
		if ( EffectPlayer.At( Scene, up, null, 2, 1, TyphonDress.FogComes( Large ) ) is null )
			TyphonEffects.BuildAura( GameObject, Aura.Ether, (Large ? 1.75f : 0.85f) * Space.Metre );
		else
			EffectPlayer.At( Scene, new Transform( Vector3.Zero, up.Rotation ), GameObject, Lasts - 0.8f, 1, TyphonDress.FogStays( Large ) );
		TyphonSpot.Put( GameObject, "Play_Phantom_Etheric_Aftermath_Smoke" );
	}

	protected override void OnUpdate()
	{
		if ( IsProxy )
			return;
		if ( age > Lasts )
		{
			DestroyGameObject();
			return;
		}
		if ( !next || !Maker.IsValid() )
			return;
		next = 0.25f;
		float radius = (Large ? 1.75f : 0.85f) * Space.Metre, height = (Large ? 3.1f : 2.45f) * Space.Metre;
		foreach ( var victim in Typhon.Victims( Scene, WorldPosition + Vector3.Up * height / 2, height / 2 + radius, Maker ).ToArray() )
		{
			var to = victim.WorldPosition - WorldPosition;
			if ( to.WithZ( 0 ).Length < radius + 12 && to.z < height && to.z > -2 * Space.Metre )
			{
				if ( Maker.Minds( victim ) )
					Maker.Hurt( victim, 3, Vector3.Up );
			}
		}
	}
}

/// <summary>Lights don't hold steady near those that are full of electricity. Every machine sees to that by itself.</summary>
public sealed class TyphonStatic : Component
{
	const float Reach = 8 * Space.Metre;

	sealed class Lamp
	{
		public Color Own;
		public float Shines = 1;
		public TimeUntil Next;
	}

	readonly Dictionary<Light, Lamp> lights = new();
	readonly Dictionary<SceneLight, Lamp> lamps = new();
	TimeUntil look;

	internal static void Need( Scene scene )
	{
		if ( Application.IsDedicatedServer || scene.GetAllComponents<TyphonStatic>().Any() )
			return;
		var go = scene.CreateObject( true );
		go.Name = "Typhon static";
		go.Flags |= GameObjectFlags.NotSaved | GameObjectFlags.NotNetworked;
		go.AddComponent<TyphonStatic>();
	}

	protected override void OnUpdate()
	{
		if ( look )
		{
			look = 0.4f;
			var sources = Scene.GetAllComponents<Typhon>().Where( x => x.Kind?.Aura == Aura.Electric && !x.Dying && x.Health > 0 && !x.Nulled ).Select( x => x.Middle ).ToArray();
			if ( sources.Length == 0 )
			{
				DestroyGameObject();
				return;
			}
			bool Near( Vector3 at ) => sources.Any( x => x.Distance( at ) < Reach );

			foreach ( var gone in lights.Keys.Where( x => !x.IsValid() || !Near( x.WorldPosition ) ).ToArray() )
				Restore( gone );
			// Not the glow of what they do themselves
			foreach ( var light in Scene.GetAllComponents<Light>().Where( x => x is not DirectionalLight && !lights.ContainsKey( x ) && Near( x.WorldPosition ) && !x.GameObject.Flags.Contains( GameObjectFlags.NotNetworked ) ) )
				lights[light] = new Lamp { Own = light.LightColor };

			var near = Scene.GetAllComponents<StationWorld>().SelectMany( x => sources.SelectMany( y => x.LampsNear( y, Reach ) ) ).ToHashSet();
			foreach ( var gone in lamps.Keys.Where( x => !near.Contains( x ) ).ToArray() )
				Restore( gone );
			foreach ( var lamp in near )
			{
				if ( !lamps.ContainsKey( lamp ) )
					lamps[lamp] = new Lamp { Own = lamp.LightColor };
			}
		}

		foreach ( var (light, lamp) in lights )
		{
			if ( light.IsValid() && Flickers( lamp ) )
				light.LightColor = lamp.Own * lamp.Shines;
		}
		foreach ( var (light, lamp) in lamps )
		{
			if ( light.IsValid() && Flickers( lamp ) )
				light.LightColor = lamp.Own * lamp.Shines;
		}
	}

	/// <summary>Whether it's any brighter or darker than a moment ago.</summary>
	static bool Flickers( Lamp lamp )
	{
		if ( !lamp.Next )
			return false;
		float pick = Game.Random.Float();
		(lamp.Shines, lamp.Next) = pick < 0.3f ? (Game.Random.Float( 0, 0.25f ), Game.Random.Float( 0.04f, 0.14f )) : pick < 0.6f ? (Game.Random.Float( 0.4f, 0.8f ), 0.07f) : (1, Game.Random.Float( 0.1f, 0.7f ));
		return true;
	}

	void Restore( Light light )
	{
		if ( lights.Remove( light, out var lamp ) && light.IsValid() )
			light.LightColor = lamp.Own;
	}

	void Restore( SceneLight light )
	{
		if ( lamps.Remove( light, out var lamp ) && light.IsValid() )
			light.LightColor = lamp.Own;
	}

	protected override void OnDestroy()
	{
		foreach ( var light in lights.Keys.ToArray() )
			Restore( light );
		foreach ( var light in lamps.Keys.ToArray() )
			Restore( light );
	}
}
