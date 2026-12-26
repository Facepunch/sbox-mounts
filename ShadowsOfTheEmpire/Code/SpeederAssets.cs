using Sandbox;
using Sandbox.Mounting;
using System.Collections.Generic;
using System.Linq;

namespace ShadowsOfTheEmpire;

// One immutable set per mount. Both the vehicle preview and live craft
// resolve the same DATA03 models. No retail content in the prefab.
internal sealed class SpeederAssets : ResourceLoader<GameMount>
{
	internal const string NameBase = "models/vehicles/snowspeeder";
	const string ModelPath = "mount://sote/" + NameBase + ".vmdl";
	readonly List<Resource> resources = new();
	internal Model Hull, Beam, Cable, Body;
	internal SpeederPanel[] Panels;
	internal Model[][] Expl;
	internal Model[] Explosion => Expl?[0];
	internal int Capacity;

	internal static SpeederAssets Current()
	{
		var mount = Sandbox.Mounting.Directory.Get( "sote" );
		if ( mount?.GetByPath( ModelPath ) is not SpeederAssets assets || assets.IsShutdown ) return null;
		if ( assets.Hull == null ) Model.Load( ModelPath );
		return assets.Hull == null ? null : assets;
	}

	protected override object Load()
	{
		if ( IsShutdown || Hull != null ) return Hull;
		using var data = Host.OpenData( "DATA03.DLL" );
		using var exe = Host.OpenData( "Shadows.exe" );
		var level = LevelData.Read( data );
		var staged = new List<Resource>();
		var meshes = new PcMeshes( level, new PcPictures( exe ), "sote/vehicles/spdr", staged );
		var asset = level.LoadSpeeder( meshes );
		Expl = [
			level.ExplosionFrames( meshes, "sote/vehicles/spdr", 120, 10, 511 ),
			level.ExplosionFrames( meshes, "sote/vehicles/spdr/secondary", 120, 10, 521, 30 ),
			level.ExplosionFrames( meshes, "sote/vehicles/spdr/dark", 120, 12, 533, 60 ),
			level.ExplosionFrames( meshes, "sote/vehicles/spdr/muzzle", 120, 10, 511, 90 )
		];
		(Hull, Beam, Capacity, Cable, Body, Panels) = asset;
		resources.AddRange( staged );
		return Hull;
	}

	internal HothBlasters BlastersFor( Scene scene )
	{
		// An older generation may still be finishing its last shots.
		var blasts = scene.GetAllComponents<HothBlasters>().FirstOrDefault( x => x.Source == this );
		if ( !blasts.IsValid() )
		{
			var obj = scene.CreateObject( true );
			obj.Flags |= GameObjectFlags.NotSaved;
			obj.Name = "Hoth blasters";
			blasts = obj.AddComponent<HothBlasters>();
		}
		blasts.Acquire( this );
		return blasts;
	}

	protected override void Shutdown()
	{
		Hull = Beam = Cable = Body = null;
		Panels = null;
		Expl = null;
		resources.Clear();
		base.Shutdown();
	}
}
