using System;
using System.Collections.ObjectModel;
using System.Reactive;
using System.Reactive.Subjects;
using System.Windows.Input;
using Avalonia.Media.Imaging;
using ReactiveUI;
using SongLibrary.Models;
using SongLibrary.Services.Contracts;

namespace SongLibrary.ViewModels
{
    public class SongDetailViewModel : ViewModelBase
    {
        private string _title = string.Empty;
        public string Title
        {
            get => _title;
            private set => this.RaiseAndSetIfChanged(ref _title, value);
        }

        private string _artist = string.Empty;
        public string Artist
        {
            get => _artist;
            private set => this.RaiseAndSetIfChanged(ref _artist, value);
        }

        private string _lastPracticedText = string.Empty;
        public string LastPracticedText
        {
            get => _lastPracticedText;
            private set => this.RaiseAndSetIfChanged(ref _lastPracticedText, value);
        }

        private ObservableCollection<Bitmap> _images;
        public ObservableCollection<Bitmap> Images
        {
            get => _images;
            private set => this.RaiseAndSetIfChanged(ref _images, value);
        }

        public ICommand NavigateBackCommand { get; }
        private Subject<Unit> _navigateBack;
        public IObservable<Unit> NavigateBack => _navigateBack;

        private readonly IImageStorageService _imageStorageService;

        public SongDetailViewModel(IImageStorageService imageStorageService)
        {
            _imageStorageService = imageStorageService;
            _images = new ObservableCollection<Bitmap>();
            
            _navigateBack = new Subject<Unit>();
            NavigateBackCommand = ReactiveCommand.Create(() => 
            {
                _navigateBack.OnNext(Unit.Default);
            });
        }

        public void LoadSong(Song song)
        {
            Title = song.Title;
            Artist = song.Artist ?? string.Empty;
            LastPracticedText = $"Last practiced: {song.LastPracticed:MMMM d, yyyy}";

            LoadImages(song);
        }

        private void LoadImages(Song song)
        {
            Images.Clear();

            foreach (var imageId in song.ImageIds)
            {
                var bitmap = _imageStorageService.LoadImage(imageId, "png");
                if (bitmap != null)
                {
                    Images.Add(bitmap);
                }
            }
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                foreach (var image in Images)
                {
                    image.Dispose();
                }
                _navigateBack.Dispose();
            }
            base.Dispose(disposing);
        }
    }
}