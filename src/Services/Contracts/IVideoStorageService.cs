namespace Rehearse.Services.Contracts;

public interface IVideoStorageService
{
    string GetVideoPath(Guid videoId);
    bool VideoExists(Guid videoId);
    void DeleteVideo(Guid videoId);
}