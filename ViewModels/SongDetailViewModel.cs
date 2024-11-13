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

        private string _notes = string.Empty;
        public string Notes
        {
            get => _notes;
            set => this.RaiseAndSetIfChanged(ref _notes, value);
        }

        private bool _isNotesVisible;
        public bool IsNotesVisible
        {
            get => _isNotesVisible;
            set => this.RaiseAndSetIfChanged(ref _isNotesVisible, value);
        }

        private ObservableCollection<Bitmap> _images;
        public ObservableCollection<Bitmap> Images
        {
            get => _images;
            private set => this.RaiseAndSetIfChanged(ref _images, value);
        }

        private bool _hasInitialized;
        public bool HasInitialized
        {
            get => _hasInitialized;
            private set => this.RaiseAndSetIfChanged(ref _hasInitialized, value);
        }

        public ICommand NavigateBackCommand { get; }
        public ICommand ToggleNotesCommand { get; }
        public ICommand SaveNotesCommand { get; }

        private Subject<Unit> _navigateBack;
        public IObservable<Unit> NavigateBack => _navigateBack;

        private readonly IImageStorageService _imageStorageService;
        private readonly ISongDataService _songDataService;
        private Song? _currentSong;

        public SongDetailViewModel(IImageStorageService imageStorageService, ISongDataService songDataService)
        {
            _imageStorageService = imageStorageService;
            _songDataService = songDataService;
            _images = new ObservableCollection<Bitmap>();
            _navigateBack = new Subject<Unit>();

            NavigateBackCommand = ReactiveCommand.Create(() =>
            {
                _navigateBack.OnNext(Unit.Default);
            });


            ToggleNotesCommand = ReactiveCommand.Create(() =>
            {
                IsNotesVisible = !IsNotesVisible;
                HasInitialized = true;
            });

            SaveNotesCommand = ReactiveCommand.CreateFromTask(async () =>
            {
                if (_currentSong != null)
                {
                    _currentSong.Notes = Notes;
                    await _songDataService.SaveSongsAsync(new[] { _currentSong });
                }
            });
        }

        public void LoadSong(Song song)
        {
            _currentSong = song;
            Title = song.Title;
            Artist = song.Artist ?? string.Empty;
            LastPracticedText = $"Last practiced: {song.LastPracticed:MMMM d, yyyy}";
            Notes = song.Notes;
            HasInitialized = false;
            IsNotesVisible = false;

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