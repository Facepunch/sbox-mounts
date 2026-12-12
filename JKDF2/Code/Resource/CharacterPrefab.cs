using System;

namespace SithEngine;

public sealed record SithCharacterDef(
	string Id,
	string Title,
	string Model3do,
	string SoundClass,
	SithSaberColor DefaultSaberColor = SithSaberColor.Green );

public sealed class SithCharacterPrefabLoader( SithCharacterDef def ) : ResourceLoader<SithMount>
{
	private static readonly IReadOnlyDictionary<string, SithCharacterDef> KnownCharacters =
		new Dictionary<string, SithCharacterDef>( StringComparer.OrdinalIgnoreCase )
		{
			["ky"] = new( "kyle_katarn", "Kyle Katarn", "ky.3do", "ky.snd", SithSaberColor.Green ),
			["kyb3"] = new( "krugon", "Krugon (Cyborg)", "kyB3.3do", "kyMP4.snd", SithSaberColor.Red ),
			["kyc5"] = new( "one_eye", "One-Eye", "kyC5.3do", "kyMP1.snd", SithSaberColor.Yellow ),
			["kyd0"] = new( "trainer", "Trainer", "kyD0.3do", "kyMP3.snd", SithSaberColor.Blue ),
			["kye6"] = new( "dark_kyle", "Dark Kyle", "kyE6.3do", "kyMP2.snd", SithSaberColor.Red ),
			["kyf2"] = new( "veamon", "Veamon (Silver)", "kyF2.3do", "kyMP1.snd", SithSaberColor.Blue ),
			["kyg7"] = new( "admiral", "Admiral", "kyG7.3do", "kyMP3.snd", SithSaberColor.Red ),
			["kyh4"] = new( "mandalorian", "Mandalorian (Boba Fett)", "kyH4.3do", "kyBobaFett.snd", SithSaberColor.Green ),
			["kyj1"] = new( "dark_rahn", "Dark Rahn", "kyJ1.3do", "kyJerec.snd", SithSaberColor.DarkRed ),
			["kyk7"] = new( "santiago", "Santiago", "kyK7.3do", "kyMP2.snd", SithSaberColor.Orange ),
			["kyl8"] = new( "rugar", "Rugar (Scarface)", "kyL8.3do", "kyMP4.snd", SithSaberColor.Red ),
			["kya9"] = new( "sariss", "Sariss", "kyA9.3do", "kyfemale.snd", SithSaberColor.Blue ),
			["kya10"] = new( "jan_ors", "Jan Ors", "kyA10.3do", "kyfemale.snd", SithSaberColor.Green ),
			["kya11"] = new( "commando", "Imperial Commando", "kyA11.3do", "kyMP1.snd", SithSaberColor.Red ),
			["kya12"] = new( "officer", "Imperial Officer", "kyA12.3do", "kyMP3.snd", SithSaberColor.Red ),
			["kym13"] = new( "stormtrooper", "Stormtrooper", "kyM13.3do", "kyTrooper.snd", SithSaberColor.Red ),
			["kyi14"] = new( "bossk", "Bossk (Trandoshan)", "kyI14.3do", "kybossk.snd", SithSaberColor.Orange ),
			["kya15"] = new( "tusken", "Tusken Raider", "kyA15.3do", "kytusken.snd", SithSaberColor.Orange ),
			["kya16"] = new( "c3po", "C-3PO (Cybot)", "kyA16.3do", "ky3po.snd", SithSaberColor.Yellow ),
			["kya17"] = new( "greedo", "Greedo (Rodian)", "kyA17.3do", "kygreedo.snd", SithSaberColor.Green ),
			["kya18"] = new( "yun", "Yun", "kyA18.3do", "kyYun.snd", SithSaberColor.Yellow ),
			["kya19"] = new( "jerec", "Jerec", "kyA19.3do", "kyJerec.snd", SithSaberColor.Red ),
			["kyt0"] = new( "jedi_green", "Jedi (Green)", "kyT0.3do", "kyMP2.snd", SithSaberColor.Green ),
			["kyu0"] = new( "jedi_gold", "Jedi (Gold)", "kyU0.3do", "kyMP1.snd", SithSaberColor.Yellow ),
			["kyv0"] = new( "jedi_blue", "Jedi (Blue)", "kyV0.3do", "kyMP2.snd", SithSaberColor.Blue ),
			["kyw0"] = new( "jedi_purple", "Jedi (Purple)", "kyW0.3do", "kyMP3.snd", SithSaberColor.Purple ),
			["kyx0"] = new( "jedi_red", "Jedi (Red)", "kyX0.3do", "kyMP4.snd", SithSaberColor.Red ),
			["kyy0"] = new( "jedi_orange", "Jedi (Orange)", "kyY0.3do", "kyMP3.snd", SithSaberColor.Orange ),
		};

	public static IReadOnlyList<SithCharacterDef> BuildCatalog( SithMount host )
	{
		var datEntries = host?.LoadMpModels();
		if ( datEntries is null || datEntries.Count == 0 )
			return [.. KnownCharacters.Values];

		var result = new List<SithCharacterDef>( datEntries.Count );
		var seenIds = new HashSet<string>( StringComparer.OrdinalIgnoreCase );

		foreach ( var entry in datEntries )
		{
			var stem = System.IO.Path.GetFileNameWithoutExtension( entry.Model3do );
			if ( string.IsNullOrWhiteSpace( stem ) )
				continue;

			if ( KnownCharacters.TryGetValue( stem, out var known ) )
			{
				var soundClass = !string.IsNullOrWhiteSpace( entry.SoundClass ) ? entry.SoundClass : known.SoundClass;
				if ( seenIds.Add( known.Id ) )
					result.Add( known with { Model3do = entry.Model3do, SoundClass = soundClass } );
			}
			else
			{
				var id = stem.ToLowerInvariant();
				if ( !seenIds.Add( id ) )
					continue;

				var uiTitle = host?.GetUiString( stem );
				var title = !string.IsNullOrWhiteSpace( uiTitle ) ? uiTitle : stem;
				result.Add( new SithCharacterDef( id, title, entry.Model3do, entry.SoundClass ) );
			}
		}

		return result;
	}

	private PrefabFile _prefab;

	protected override async Task<object> LoadAsync()
	{
		var modelUrl = Host?.FindModelUrl( def.Model3do );
		if ( string.IsNullOrWhiteSpace( modelUrl ) )
			return null;

		var model = Model.Load( modelUrl );
		if ( model is null || model.IsError )
			return null;

		var builder = new PrefabBuilder()
			.WithName( Path )
			.WithMetadata( "Title", $"Character: {def.Title}" )
			.WithMetadata( "Group", Host.Title );

		using ( builder.Scope() )
		{
			Game.ActiveScene.Enabled = false;
			var go = new GameObject( true, def.Title ) { NetworkMode = NetworkMode.Object };
			go.Tags.Add( "prop" );
			go.Tags.Add( "removable" );
			go.Tags.Add( "sith_mannequin" );

			var visual = new GameObject( go, true, "Model" );
			var renderer = visual.AddComponent<SkinnedModelRenderer>();
			renderer.Model = model;
			renderer.UseAnimGraph = false;

			float feetZ = model.Bounds.Mins.z;
			var capsule = go.AddComponent<CapsuleCollider>();
			capsule.Radius = 16f;
			capsule.Start = Vector3.Up * (feetZ + 16f);
			capsule.End = Vector3.Up * (feetZ + 56f);

			var body = go.AddComponent<Rigidbody>();
			body.MotionEnabled = false;
			body.EnableImpactDamage = false;
			body.Locking = new PhysicsLock { Pitch = true, Roll = true };

			var mannequin = go.AddComponent<SithCharacterMannequin>();
			mannequin.CharacterId = def.Id;
			mannequin.DisplayName = def.Title;
			mannequin.Model3do = def.Model3do;
			mannequin.ModelUrl = modelUrl;
			mannequin.SoundClass = def.SoundClass;
			mannequin.DefaultSaberColor = def.DefaultSaberColor;
			mannequin.VisualObject = visual;
			mannequin.Renderer = renderer;
			mannequin.Collider = capsule;
		}

		return _prefab = builder.Create();
	}

	protected override void Shutdown()
	{
		if ( _prefab is not null )
			PrefabBuilder.Destroy( _prefab );
		_prefab = null;
	}
}
