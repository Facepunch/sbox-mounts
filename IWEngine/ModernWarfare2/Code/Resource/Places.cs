namespace ModernWarfareTwo;

/// <summary>Things that have to be read ahead on a worker thread, as they would hold up the game otherwise.</summary>
interface IPrepared
{
	Task Prepare();
}
