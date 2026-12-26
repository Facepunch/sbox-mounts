using System;

namespace EvolutionEngine;

/// <summary>Switched on and off by a <see cref="ControlConsole"/>.</summary>
public interface IPowered
{
	bool Powered { get; set; }
}

/// <summary>What the mount's entities have in common: whom they affect, who may use them, and their effects.</summary>
internal static class EntityEffects
{
	/// <summary>The host sees a client's player a little late, so requests get the same slack that the Sandbox game gives.</summary>
	const float ReachSlack = 32;

	const string BlastPrefab = "/prefabs/engine/explosion_med.prefab";

	/// <summary>The first health on an object that others can restore. One object can have several damageables.</summary>
	public static Component.IDamageable HealthOf( GameObject target )
		=> target.IsValid() ? target.GetComponents<Component.IDamageable>().FirstOrDefault( x => x.MaxHealth > 0 ) : null;

	public static Component.IDamageable ArmourOf( GameObject target )
		=> target.IsValid() ? target.GetComponents<Component.IDamageable>().FirstOrDefault( x => x.MaxArmour > 0 ) : null;

	/// <summary>For requests to the host: the player behind one, if it is the caller's own and close enough to use the target.</summary>
	public static PlayerController UserOf( GameObject source, GameObject target )
	{
		var player = source.IsValid() ? source.Root.GetComponent<PlayerController>() : null;
		if ( !player.IsValid() || (Networking.IsActive && player.Network.Owner != Rpc.Caller) ) return null;
		var eye = player.EyeTransform.Position;
		return target.GetBounds().ClosestPoint( eye ).Distance( eye ) <= player.ReachLength * player.WorldTransform.UniformScale + ReachSlack ? player : null;
	}

	public static bool CanSee( GameObject source, Vector3 from, GameObject target, Vector3 to )
	{
		var trace = source.Scene.Trace.Ray( from, to ).IgnoreGameObjectHierarchy( source.Root ).WithoutTags( "trigger" ).Run();
		return !trace.Hit || trace.GameObject?.Root == target.Root;
	}

	/// <summary>Host only.</summary>
	public static void Explode( GameObject source, GameObject attacker, Vector3 position, float radius, float damage )
	{
		if ( ResourceLibrary.Get<PrefabFile>( BlastPrefab ) is not { } prefab )
		{
			Log.Warning( $"Can't find {BlastPrefab}" );
			return;
		}
		var blast = GameObject.Clone( prefab, new CloneConfig { Transform = new Transform( position ), StartEnabled = false } );
		foreach ( var area in blast.GetComponentsInChildren<RadiusDamage>( true ) )
		{
			area.Radius = radius;
			area.DamageAmount = damage;
			area.Attacker = attacker.IsValid() ? attacker : blast;
			area.Ignore = source;
			area.DamageTags ??= new();
			area.DamageTags.Add( "explosion" );
		}
		blast.Enabled = true;
		blast.NetworkSpawn( true, null );
	}

	/// <summary>Host only. Spawns one of the mount's own items.</summary>
	public static void SpawnItem( string name, Vector3 position )
	{
		if ( GameObject.GetPrefab( $"mount://warframe/entities/items/{name}.prefab" ) is not { } prefab ) return;
		var item = prefab.Clone( new CloneConfig { Transform = new Transform( position, Rotation.FromYaw( Game.Random.Float( 360 ) ) ), StartEnabled = false } );
		item.NetworkSpawn( true, null );
	}

	public static void PlaySound( Vector3 position, string path )
	{
		if ( Application.IsDedicatedServer ) return;
		// Some sounds belong to the Sandbox game, so another game can lack them.
		if ( ResourceLibrary.Get<SoundEvent>( path ) is { } sound ) Sound.Play( sound, position );
	}

	/// <summary>A line that lasts a moment, for shots and sparks.</summary>
	public static void Flash( Scene scene, Vector3 from, Vector3 to, Color color, float width )
	{
		if ( Application.IsDedicatedServer ) return;
		var flash = new GameObject( true, "flash" ) { NetworkMode = NetworkMode.Never, Flags = GameObjectFlags.NotSaved };
		flash.AddComponent<TemporaryEffect>().DestroyAfterSeconds = 0.08f;
		var line = flash.AddComponent<LineRenderer>();
		line.UseVectorPoints = true;
		line.VectorPoints = [from, to];
		line.Color = color;
		line.Width = width;
		line.Additive = true;
		line.Opaque = false;
		line.CastShadows = false;
		line.Face = SceneLineObject.FaceMode.Camera;
	}
}
