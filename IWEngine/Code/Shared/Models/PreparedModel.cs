namespace IWEngine;

/// <summary>Things that have to be read ahead on a worker thread, as they would hold up the game otherwise.</summary>
interface IPrepared
{
	Task Prepare();
}

static class PreparedModel
{
	/// <summary>
	/// Load a model without holding up the game: everything slow is read on a worker thread first. The engine's
	/// own load does it all on the main thread.
	/// </summary>
	public static async Task<Model> LoadAsync( string path )
	{
		if ( path is null ) return null;
		if ( IWMount.Find( path ) is IPrepared loader && ResourceLibrary.Get<Model>( path ) is null ) await loader.Prepare();
		return await Model.LoadAsync( path );
	}
}
