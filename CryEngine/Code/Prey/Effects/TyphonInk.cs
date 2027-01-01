using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Sandbox;
using Prey.Maps;

namespace Prey;

/// <summary>What's left of a Typhon on walls and floors: ink, by the game's own pictures of it. Every machine has its own.</summary>
internal static class TyphonInk
{
	const string Marks = "materials/arkdecals/alien/";
	static readonly string[] small = { Marks + "aliengib_splat_00.mtl", Marks + "aliengib_splat_01.mtl", Marks + "aliengib_splat_02.mtl", Marks + "aliengib_splat_03.mtl" };

	/// <summary>How many there are at a time, and for how long.</summary>
	const int Most = 70;
	const float Lasts = 45;

	static readonly Queue<GameObject> marks = new();
	static Task ready;
	static PreyGameMount readyFor;

	/// <summary>Reads what's needed for it.</summary>
	public static void Prepare()
	{
		if ( Application.IsDedicatedServer || PreyGameMount.Current is not { } host || readyFor == host && ready is { IsFaulted: false } )
			return;
		readyFor = host;
		ready = GameTask.RunInThreadAsync( () =>
		{
			foreach ( var path in small )
				host.Station.Materials.Prepare( path, 0 );
		} );
	}

	/// <summary>Ink flies on from where something is hit, and sticks to what it comes to.</summary>
	public static void Splash( Scene scene, Vector3 at, Vector3 along, float size )
	{
		Prepare();
		if ( ready is not { IsCompletedSuccessfully: true } || readyFor is not { } host )
			return;
		var way = (along + Vector3.Random * 0.35f).Normal;
		var hit = Reach( scene, at, way * 3 * Space.Metre );
		if ( !hit.Hit )
			hit = Reach( scene, at + way * 0.8f * Space.Metre, Vector3.Down * 3 * Space.Metre );
		if ( hit.Hit )
			Put( host, scene, hit.HitPosition, hit.Normal, size );
	}

	static SceneTraceResult Reach( Scene scene, Vector3 from, Vector3 by )
		=> scene.Trace.Ray( from, from + by ).WithoutTags( "trigger", "player", "npc", "ragdoll", "debris", "water" ).Run();

	static void Put( PreyGameMount host, Scene scene, Vector3 at, Vector3 out_, float size )
	{
		if ( host.Station.Materials.GetDecal( Game.Random.FromArray( small ) ) is not { } look )
			return;
		while ( marks.Count >= Most )
			marks.Dequeue()?.Destroy();
		var go = scene.CreateObject( false );
		go.Name = "Typhon ink";
		go.Flags |= GameObjectFlags.NotSaved | GameObjectFlags.NotNetworked;
		go.WorldPosition = at + out_ * 0.5f;
		go.WorldRotation = Rotation.LookAt( -out_ ) * Rotation.FromRoll( Game.Random.Float( 360 ) );
		var mark = go.AddComponent<Decal>();
		mark.Decals = new List<DecalDefinition> { look };
		mark.Size = new Vector2( size, size ) * Game.Random.Float( 0.8f, 1.3f );
		mark.Depth = 10;
		mark.Scale = 1f;
		mark.AttenuationAngle = 1f;
		go.AddComponent<TyphonStain>().Lasts = Lasts * Game.Random.Float( 0.8f, 1.2f );
		go.Enabled = true;
		marks.Enqueue( go );
	}

	/// <summary>A thing at a place for a few seconds.</summary>
	public static GameObject Spot( Scene scene, Vector3 at, float lasts )
	{
		var go = scene.CreateObject( true );
		go.Name = "Typhon ink";
		go.Flags |= GameObjectFlags.NotSaved | GameObjectFlags.NotNetworked;
		go.WorldPosition = at;
		go.AddComponent<TemporaryEffect>().DestroyAfterSeconds = lasts;
		return go;
	}
}

/// <summary>A mark that fades in the end.</summary>
[Hide]
public sealed class TyphonStain : Component
{
	public float Lasts { get; set; }
	TimeSince age;

	protected override void OnStart() => age = 0;

	protected override void OnUpdate()
	{
		float left = Lasts - age;
		if ( left <= 0 )
			DestroyGameObject();
		else if ( left < 4 && GetComponent<Decal>() is { } mark )
			mark.ColorTint = Color.White.WithAlpha( left / 4 );
	}
}
