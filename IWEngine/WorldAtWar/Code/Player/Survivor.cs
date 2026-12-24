using WorldAtWar.Formats;

namespace WorldAtWar;

/// <summary>The people that players can be.</summary>
public enum Survivor
{
	[Title( "Like the Original" )] Original,
	[Title( "Dempsey" )] Dempsey,
	[Title( "Nikolai" )] Nikolai,
	[Title( "Takeo" )] Takeo,
	[Title( "Richtofen" )] Richtofen,
	[Title( "Marine 1" )] Marine1,
	[Title( "Marine 2" )] Marine2,
	[Title( "Marine 3" )] Marine3,
	[Title( "Marine 4" )] Marine4
}

/// <summary>Someone from the game, who is put together from several of its models.</summary>
sealed record SurvivorKind( Survivor Who, string Title, string About, string[] Parts, string Arms = SurvivorKind.MarineArms )
{
	/// <summary>The arms that everyone has in the zombies maps.</summary>
	public const string MarineArms = GunKind.Arms;
	/// <summary>Only the campaign has these.</summary>
	const string RussianArms = "viewmodel_rus_guard_arms";
	/// <summary>Levels of the campaign with those arms, in case one is missing.</summary>
	static string[] RussianZones => ["ber3", "ber1", "see1", "ber3b", "ber2", "sniper"];

	const string FromMarines = "One of the four Marines of Nacht der Untoten and Verrückt.";

	// Made anew each time, as s&box keeps static values when code changes while it runs
	public static SurvivorKind[] All =>
	[
		new( Survivor.Dempsey, "Dempsey", "Tank Dempsey, United States Marine Corps.", ["char_usa_marine_polonsky_zomb"] ),
		new( Survivor.Nikolai, "Nikolai", "Nikolai Belinski, Red Army.", ["char_rus_guard_chernova_zomb"], RussianArms ),
		new( Survivor.Takeo, "Takeo", "Takeo Masaki, Imperial Japanese Army.", ["char_jap_impinf_officer_body_zomb", "char_jap_impinf_officer_head", "char_jap_impinf_officer_hat_zomb"] ),
		new( Survivor.Richtofen, "Richtofen", "Doctor Edward Richtofen.", ["char_ger_ansel_body_zomb", "char_ger_ansel_head_zomb", "char_ger_waffen_officercap1_zomb"] ),
		new( Survivor.Marine1, "Marine 1", FromMarines, ["char_usa_marine_player_body1_1", "char_usa_marine_head1_1", "char_usa_raider_helm1", "char_usa_raider_gear2"] ),
		new( Survivor.Marine2, "Marine 2", FromMarines, ["char_usa_marine_player_body2_1", "char_usa_marine_head2_2", "char_usa_raider_helm2", "char_usa_raider_gear3"] ),
		new( Survivor.Marine3, "Marine 3", FromMarines, ["char_usa_marine_player_body1_1", "char_usa_marine_head3_3", "char_usa_raider_helm2", "char_usa_raider_gear2"] ),
		new( Survivor.Marine4, "Marine 4", FromMarines, ["char_usa_marine_player_body2_1", "char_usa_marine_head4_4", "char_usa_raider_helm1", "char_usa_raider_gear3"] )
	];

	/// <summary>The first two maps came before anyone had a name.</summary>
	static Survivor[] CastOf( string map ) => map is "nacht_der_untoten" or "verruckt"
		? [Survivor.Marine1, Survivor.Marine2, Survivor.Marine3, Survivor.Marine4]
		: [Survivor.Dempsey, Survivor.Nikolai, Survivor.Takeo, Survivor.Richtofen];

	/// <summary>Who somebody is that leaves it to the game, by the order in which they came.</summary>
	public static Survivor Deal( string map, int order ) => CastOf( map ) is var cast ? cast[Math.Max( 0, order ) % cast.Length] : default;

	public static SurvivorKind Find( Survivor who ) => All.FirstOrDefault( x => x.Who == who );

	string BodyPath => $"models/players/{Who.ToString().ToLowerInvariant()}";
	static string ArmsPath( string arms ) => $"models/players/arms/{arms}";
	public string Model => $"mount://{GameMount.Id}/{BodyPath}.vmdl";
	public string ArmsModel => $"mount://{GameMount.Id}/{ArmsPath( Arms )}.vmdl";
	public static string UsualArms => $"mount://{GameMount.Id}/{ArmsPath( MarineArms )}.vmdl";

	/// <summary>List everyone that this installation has.</summary>
	/// <param name="zoneOf">Where a model is among those that were read already, or null.</param>
	/// <returns>Who can be played.</returns>
	public static HashSet<Survivor> Register( MountContext context, GameMount host, Func<string, string> zoneOf )
	{
		var found = new HashSet<Survivor>();
		if ( zoneOf( MarineArms ) is null ) return found;
		foreach ( var name in new[] { MarineArms, RussianArms } )
		{
			string[] zones = zoneOf( name ) is { } zone ? [zone] : name == RussianArms ? RussianZones.Where( host.HasZone ).ToArray() : [];
			context.Add( ResourceType.Model, ArmsPath( name ), new ArmsLoader( name, zones, zoneOf( MarineArms ) ) );
		}
		foreach ( var kind in All )
		{
			// Hats and gear can be missing, but not the body
			if ( zoneOf( kind.Parts[0] ) is null ) continue;
			context.Add( ResourceType.Model, kind.BodyPath, new BodyLoader( kind.Parts.Select( x => (x, zoneOf( x )) ).Where( x => x.Item2 is not null ).ToArray() ) );
			found.Add( kind.Who );
		}
		return found;
	}

	/// <summary>Load one of these models without holding up the game.</summary>
	public static async Task<Model> LoadAsync( string path )
	{
		if ( Sandbox.Mounting.Directory.Get( GameMount.Id )?.GetByPath( path ) is PartsLoader loader && ResourceLibrary.Get<Model>( path ) is null )
		{
			await GameTask.RunInThreadAsync( loader.Prepare );
			await GameTask.MainThread();
		}
		return await global::Sandbox.Model.LoadAsync( path );
	}

	/// <summary>Builds one model from several.</summary>
	abstract class PartsLoader : ResourceLoader<GameMount>
	{
		readonly object _lock = new();
		(ZoneBone[] Bones, ModelPiece[] Pieces)? _read;

		protected abstract (ZoneBone[] Bones, ModelPiece[] Pieces) Read();
		protected virtual void Complete( ModelBuilder builder, ZoneBone[] bones, ModelPiece[] pieces ) { }

		(ZoneBone[] Bones, ModelPiece[] Pieces) Get()
		{
			lock ( _lock ) return _read ??= Read();
		}

		public void Prepare()
		{
			foreach ( var piece in Get().Pieces ) Host.Materials.Prepare( piece.Material );
		}

		protected override object Load()
		{
			var (bones, pieces) = Get();
			_read = null;
			if ( pieces.Length == 0 ) return null;
			var builder = global::Sandbox.Model.Builder.WithName( Path );
			ModelLoader.AddBones( builder, bones );
			foreach ( var piece in pieces ) builder.AddMesh( piece.ToMesh( Host.Materials ) );
			Complete( builder, bones, pieces );
			return builder.Create();
		}
	}

	sealed class BodyLoader( (string Name, string Zone)[] parts ) : PartsLoader
	{
		protected override (ZoneBone[] Bones, ModelPiece[] Pieces) Read()
		{
			var read = new Dictionary<string, (ZoneBone[] Bones, ModelPiece[] Pieces)>();
			var skeleton = new GunSkeleton();
			foreach ( var (name, zoneName) in parts )
			{
				var zone = Host.GetZone( zoneName );
				if ( !zone.Assets.Models.TryGetValue( name, out var model ) ) continue;
				read[name] = (model.Bones, ModelPiece.Read( zone, model ));
				// Heads and hats have bones of the body in them, and go where those are
				skeleton.Add( name, model.Bones, null );
			}
			return (skeleton.Bones, skeleton.Assemble( x => read[x], [] ));
		}

		protected override void Complete( ModelBuilder builder, ZoneBone[] bones, ModelPiece[] pieces )
		{
			var limbs = BodyHitboxes.Measure( bones, pieces );
			BodyHitboxes.AddTo( builder, limbs );
			ModelLoader.AddShape( builder, pieces, !BodyRagdoll.AddTo( builder, bones, limbs ) );
		}
	}

	/// <param name="zones">Where the arms could be.</param>
	/// <param name="usual">Where those are that everyone else has.</param>
	sealed class ArmsLoader( string name, string[] zones, string usual ) : PartsLoader
	{
		protected override (ZoneBone[] Bones, ModelPiece[] Pieces) Read()
		{
			foreach ( var (zoneName, model) in zones.Select( x => (x, name) ).Append( (usual, MarineArms) ) )
				try
				{
					var zone = Host.GetZone( zoneName );
					if ( zone.Assets.Models.TryGetValue( model, out var arms ) ) return (arms.Bones, ModelPiece.Read( zone, arms ));
				}
				catch ( InvalidDataException e ) { Host.LogWarning( $"Couldn't read {zoneName}: {e.Message}" ); }
			return ([], []);
		}
	}
}
