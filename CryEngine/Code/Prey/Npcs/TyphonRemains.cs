using System;
using System.Collections.Generic;
using System.Linq;
using Sandbox;
using Prey.Maps;

namespace Prey;

/// <summary>
/// How a Typhon goes: it bursts as it dies, and there's no body any more. Lumps of it and some of its limbs are in its place, and fly off
/// from where they were on it. They stay for a while. Every machine shows that by itself.
/// </summary>
internal static class TyphonRemains
{
	/// <summary>What comes off each kind. The game has fewer of the same, but leaves the body there with them.</summary>
	/// <param name="Lumps">Which lumps, and how many.</param>
	/// <param name="Bits">How many places on it burst.</param>
	/// <param name="Limb">Whose arm it is, and how likely each of that many is to come off.</param>
	sealed record Parts( (string Lump, int Count)[] Lumps, int Bits, string Burst, string Limb, int Limbs, float Chance );

	const string Corpses = "objects/characters/aliens/aliencorpses/aliencorpse", Arms = "objects/arkeffects/characters/aliens/";
	const string PhantomArm = Arms + "phantom/limb/limb_phantom01.skinm", MimicArm = Arms + "mimic/limb/limb_mimic01.skinm";
	const string Trail = "Characters.Aliens.Shared.Death.AlienGib_Trail_01", Dies = TyphonDress.Aliens;
	const string ByMimic = Dies + "Mimic.Death.ParticleGib_Mimic", ByPhantom = Dies + "Phantom.Death.ParticleGib_Phantom", ByNightmare = Dies + "Nightmare.Death.ParticleGib_Nightmare";

	/// <summary>Round ones, and those that are strands.</summary>
	const string Small = "pieces_small", Medium = "pieces_medium", Large = "pieces_large", Huge = "pieces_xlarge", Shred = "gib_tiny", Strand = "gib_small", Rope = "gib_medium";

	static readonly Parts mimic = new( new[] { (Small, 2), (Shred, 3) }, 2, ByMimic, MimicArm, 3, 0.8f );
	static readonly Parts phantom = new( new[] { (Small, 3), (Medium, 3), (Strand, 2), (Rope, 1) }, 4, ByPhantom, PhantomArm, 2, 0.75f );
	static readonly Parts poltergeist = new( new[] { (Small, 3), (Medium, 2), (Strand, 2) }, 4, ByPhantom, MimicArm, 2, 1 );
	static readonly Parts weaver = new( new[] { (Small, 3), (Medium, 3), (Strand, 2), (Rope, 2) }, 4, ByNightmare, PhantomArm, 3, 1 );
	static readonly Parts telepath = new( new[] { (Small, 3), (Medium, 3), (Large, 2), (Rope, 2) }, 5, ByNightmare, PhantomArm, 2, 1 );
	static readonly Parts nightmare = new( new[] { (Medium, 4), (Large, 3), (Huge, 2), (Rope, 3) }, 6, ByNightmare, PhantomArm, 2, 1 );

	static Parts PartsOf( TyphonKind kind ) => kind.Id switch
	{
		"mimic" or "mimicelite" => mimic,
		"poltergeist" => poltergeist,
		"weaver" => weaver,
		"telepath" or "technopath" => telepath,
		"nightmare" => nightmare,
		_ when kind.Rig == Rig.Phantom => phantom,
		_ => null,
	};

	static ModelKey KeyOf( string lump ) => new( $"{Corpses}{lump}.cgf", null );

	/// <summary>What it needs of the game's effects.</summary>
	internal static string[] EffectsOf( TyphonKind kind ) => PartsOf( kind ) is { } parts ? new[] { parts.Burst, Trail } : Array.Empty<string>();

	/// <summary>Reads what will come off it, before that's needed.</summary>
	internal static void Prepare( TyphonKind kind )
	{
		if ( Application.IsDedicatedServer || PreyGameMount.Current is not { } host || PartsOf( kind ) is not { } parts )
			return;
		_ = GameTask.RunInThreadAsync( () =>
		{
			foreach ( var (lump, _) in parts.Lumps )
				host.Station.Prepare( KeyOf( lump ), null );
			host.Station.Prepare( new ModelKey( parts.Limb, null ), null );
		} );
	}

	/// <summary>It dies just now, and is still there to see where on it everything is.</summary>
	/// <param name="speed">How it was going.</param>
	internal static void Leave( Typhon npc, Vector3 speed )
	{
		if ( Application.IsDedicatedServer || PartsOf( npc.Kind ) is not { } parts || PreyGameMount.Current is not { } mount )
			return;
		var scene = npc.Scene;
		var middle = npc.Middle;
		var effects = npc.Effects;
		var places = effects.IsValid() ? effects.PlacesLike( "fx_gibspawn" ) : Array.Empty<string>();
		var all = new List<Vector3>();
		if ( npc.Renderer is { Model: { } model } renderer && renderer.IsValid() )
		{
			// Any of its bones that isn't somewhere else altogether
			foreach ( var bone in model.Bones.AllBones )
			{
				if ( renderer.TryGetBoneTransform( bone, out var its ) && its.Position.Distance( middle ) < npc.Kind.Height * Space.Metre )
					all.Add( its.Position );
			}
		}
		Vector3 Any() => all.Count > 0 ? all[Game.Random.Int( 0, all.Count - 1 )] : middle + Vector3.Random * 12;
		// The game has marked where they come from. What there are more of comes from all over it
		Vector3[] Of( string sort, int count )
		{
			var known = places.Where( x => x.StartsWith( "fx_gibspawn" + sort, StringComparison.OrdinalIgnoreCase ) ).OrderBy( _ => Game.Random.Float() ).Select( effects.PlaceOf ).OfType<Vector3>().ToArray();
			return Enumerable.Range( 0, count ).Select( i => i < known.Length ? known[i] : Any() ).ToArray();
		}

		foreach ( var at in Of( "prt", parts.Bits ) )
			EffectPlayer.Burst( scene, at, (Vector3.Random + Vector3.Up).Normal, parts.Burst );
		foreach ( var (lump, count) in parts.Lumps )
		{
			var (sort, mass) = lump switch { Small => ("sml", 8), Medium => ("med", 12), Large => ("lrg", 30), Huge => ("xlrg", 60), Shred => ("none", 4), _ => ("none", 8) };
			foreach ( var at in Of( sort, count ) )
				TyphonGib.Throw( scene, mount.Station.GetGib( KeyOf( lump ), mass ), at, middle, speed );
		}
		foreach ( var at in Of( "limb", parts.Limbs ) )
		{
			if ( Game.Random.Float() < parts.Chance )
				TyphonGib.Throw( scene, mount.Station.GetGib( new ModelKey( parts.Limb, null ), 6 ), at, middle, speed );
		}
		for ( int i = 0; i < 4; i++ )
			TyphonInk.Splash( scene, middle, (Vector3.Random.WithZ( 0 ) + Vector3.Down * 0.6f).Normal, Game.Random.Float( 26, 46 ) );
	}
}

/// <summary>A lump of a Typhon that lies about.</summary>
[Hide]
public sealed class TyphonGib : Component
{
	const int Most = 72;
	const float Lasts = 30;

	static readonly Queue<TyphonGib> all = new();
	TimeSince age;
	TimeUntil splash;
	float lasts;
	bool splashed;

	internal static void Throw( Scene scene, Model model, Vector3 at, Vector3 middle, Vector3 speed )
	{
		if ( model is null || model.IsError )
			return;
		while ( all.Count >= Most )
		{
			if ( all.Dequeue() is { } old && old.IsValid() )
				old.DestroyGameObject();
		}
		var go = scene.CreateObject( false );
		go.Name = "Typhon gib";
		go.Flags |= GameObjectFlags.NotSaved | GameObjectFlags.NotNetworked;
		go.Tags.Add( "debris" );
		go.WorldPosition = at;
		go.WorldRotation = Rotation.Random;
		go.AddComponent<ModelRenderer>().Model = model;
		go.AddComponent<ModelCollider>().Model = model;
		var physics = go.AddComponent<Rigidbody>();
		physics.LinearDamping = 0.35f;
		physics.AngularDamping = 0.8f;
		var gib = go.AddComponent<TyphonGib>();
		gib.lasts = Lasts * Game.Random.Float( 0.8f, 1.2f );
		go.Enabled = true;
		// Up and away from the middle of it
		var away = (at - middle).WithZ( 0 ).Normal * 0.7f + Vector3.Up + Vector3.Random * 0.4f;
		physics.Velocity = away.Normal * Game.Random.Float( 2.6f, 4.8f ) * Space.Metre + speed * 0.35f;
		physics.AngularVelocity = Vector3.Random * 9;
		EffectPlayer.At( scene, new Transform( Vector3.Zero, Rotation.Identity ), go, 1.4f, 1, "Characters.Aliens.Shared.Death.AlienGib_Trail_01" );
		all.Enqueue( gib );
	}

	protected override void OnStart()
	{
		age = 0;
		splash = Game.Random.Float( 0.8f, 1.2f );
	}

	protected override void OnUpdate()
	{
		if ( !splashed && splash )
		{
			splashed = true;
			TyphonInk.Splash( Scene, WorldPosition + Vector3.Up * 4, Vector3.Down, Game.Random.Float( 18, 34 ) );
		}
		float left = lasts - age;
		if ( left <= 0 )
			DestroyGameObject();
		else if ( left < 1.5f )
			WorldScale = left / 1.5f;
	}
}
