using System;

namespace Source1.R2;

/// <summary>
/// Titanfall 2's impact tables (scripts/impacts/*.txt, named by a weapon script's impact_effect_table): per surface game
/// material (surfaceproperties gamematerial, such as F for flesh and H for alien flesh), the particle system a hit plays (FX),
/// the one layered on for the player who fired it in the campaign (FX_attacker_layered_SP), and the Miles sound heard by
/// the shooter (Sound_attacker, 1P vs 3P) or by anyone else (Sound, 3P vs 3P). Victim-only effects and headshot rows aren't
/// played; the surface's bullet decal is placed as before, since the tables' own decal children use an unimported renderer.
/// </summary>
static class ImpactTables
{
	sealed record Table( Dictionary<string, string> Fx, Dictionary<string, string> AttackerFx, Dictionary<string, string> Sound, Dictionary<string, string> AttackerSound );

	static readonly Dictionary<string, Table> Tables = new( StringComparer.OrdinalIgnoreCase );

	static Table Get( SourceGameMount mount, string name )
	{
		lock ( Tables )
		{
			if ( Tables.TryGetValue( name, out var cached ) ) return cached;
			Table table = null;
			var path = $"scripts/impacts/{name}.txt";
			if ( mount.TryOpenContentFile( path, out var stream ) )
			{
				string text;
				using ( stream ) text = new System.IO.StreamReader( stream ).ReadToEnd();
				var root = VmtFile.ParseKeyValues( text, path, _ => { }, escapeSequences: false )
					.FirstOrDefault( x => x.IsBlock && x.Name.Equals( "ImpactTable", StringComparison.OrdinalIgnoreCase ) );
				Dictionary<string, string> Block( string block ) => new( root?.Children.FirstOrDefault( x => x.IsBlock && x.Name.Equals( block, StringComparison.OrdinalIgnoreCase ) )?.Values
					?? new Dictionary<string, string>(), StringComparer.OrdinalIgnoreCase );
				if ( root is not null )
				{
					table = new( Block( "FX" ), Block( "FX_attacker_layered_SP" ), Block( "Sound" ), Block( "Sound_attacker" ) );
					// Miles sources decode in the background; start them now so the first hit isn't silent.
					MilesPlayer.Preload( table.Sound.Values.Concat( table.AttackerSound.Values ).Where( x => !string.IsNullOrWhiteSpace( x ) ).Distinct() );
				}
			}
			return Tables[name] = table;
		}
	}

	/// <summary>Plays the table's hit for the shot's surface; false when the table or its row is missing.</summary>
	public static bool Play( SourceGameMount mount, in BaseCombatWeapon.ShotEffect shot, string name, bool attacker, bool decal = true )
	{
		if ( Application.IsDedicatedServer || !shot.Hit || (Get( mount, string.IsNullOrEmpty( name ) ? "default" : name ) ?? Get( mount, "default" )) is not { } table )
			return false;
		var material = mount.SurfaceGameMaterial( shot.Surface );
		var key = material == '\0' ? "M" : material.ToString();
		var fx = Name( table.Fx.GetValueOrDefault( key ) );
		var sound = Name( (attacker ? table.AttackerSound : table.Sound).GetValueOrDefault( key ) );
		if ( fx is null && sound is null ) return false;

		// Respawn's impacts take the surface normal as their forward axis.
		var at = new Transform( shot.HitPosition, Rotation.LookAt( shot.Normal ) );
		if ( fx is not null ) MountedEffects.Spawn( fx, at, mount.Ident );
		if ( attacker && Name( table.AttackerFx.GetValueOrDefault( key ) ) is { } layered ) MountedEffects.Spawn( layered, at, mount.Ident );
		if ( sound is not null )
		{
			var source = new GameObject( true, "impact sound" ) { WorldPosition = shot.HitPosition, NetworkMode = NetworkMode.Never, Flags = GameObjectFlags.NotSaved };
			source.AddComponent<TemporaryEffect>().DestroyAfterSeconds = 4;
			MilesPlayer.Play( sound, source, world: true );
		}
		if ( decal && shot.Surface.IsValid() )
		{
			var bulletDecal = shot.Surface.PrefabCollection.BulletImpactDecal ?? shot.Surface.GetBaseSurface()?.PrefabCollection.BulletImpactDecal;
			WeaponEffects.PlaceDecal( bulletDecal, shot.HitObject, shot.HitPosition, shot.Normal );
		}
		return true;

		static string Name( string value ) => string.IsNullOrWhiteSpace( value ) || value.Equals( "none", StringComparison.OrdinalIgnoreCase ) ? null : value;
	}
}

public sealed partial class Firearm
{
	/// <summary>A Titanfall gun's hits play its script's impact table (bullets and bolts alike) in place of the Source impact.</summary>
	protected override void OnShootImpact( in ShotEffect shot )
	{
		if ( shot.Hit && ContentMount is { } mount && mount.PlayImpact( shot, Script?.ImpactTable, LocalPlayer ) )
			return;
		base.OnShootImpact( shot );
	}
}

/// <summary>A Titanfall surface's impact prefab: <see cref="ImpactTableEffect"/> for the surface.</summary>
internal sealed class ImpactTableLoader( string surface ) : ResourceLoader<SourceGameMount>
{
	PrefabFile prefab;

	protected override object Load()
	{
		var builder = new PrefabBuilder().WithName( Path );
		using ( builder.Scope() )
		{
			Game.ActiveScene.Enabled = false;
			var root = new GameObject( true, "impact" );
			var impact = root.AddComponent<ImpactTableEffect>();
			impact.MountName = Host.Ident;
			impact.SurfacePath = surface;
		}
		return prefab = builder.Create();
	}

	protected override void Shutdown()
	{
		PrefabBuilder.Destroy( prefab );
		prefab = null;
		base.Shutdown();
	}
}

/// <summary>
/// What a struck Titanfall surface plays for any weapon's shot: its default impact table's effect and sound for the surface.
/// The weapon places the surface's decal itself.
/// </summary>
[Title( "Titanfall Impact" )]
[Category( "Titanfall 2" )]
public sealed class ImpactTableEffect : Component
{
	[Property] public string MountName { get; set; }
	[Property] public string SurfacePath { get; set; }

	protected override void OnStart()
	{
		// BaseCombatWeapon places the prefab facing into the surface.
		if ( Sandbox.Mounting.Directory.Get( MountName ) is SourceGameMount mount )
			ImpactTables.Play( mount, new BaseCombatWeapon.ShotEffect( WorldPosition, true, -WorldRotation.Forward, null, ResourceLibrary.Get<Surface>( SurfacePath ) ), null, false, decal: false );
		GameObject.Destroy();
	}
}
