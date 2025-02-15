// src\ViewModels\MainWindowViewModel.cs
using Microsoft.Extensions.DependencyInjection;
using ReactiveUI;
using SongLibrary.Models;
using SongLibrary.Services;
using SongLibrary.Services.Contracts;
using SongLibrary.ViewModels.Components;
using System;

namespace SongLibrary.ViewModels;

public class MainWindowViewModel : ViewModelBase
{
    public NotificationOverlayViewModel NotificationOverlay { get; }

    private ViewModelBase? _currentPage;
    public ViewModelBase? CurrentPage
    {
        get { return _currentPage; }
        private set { this.RaiseAndSetIfChanged(ref _currentPage, value); }
    }

    private object? _modalContent; // Content for the modal
    public object? ModalContent
    {
        get => _modalContent;
        private set => this.RaiseAndSetIfChanged(ref _modalContent, value);
    }

    private bool _isModalVisible;
    public bool IsModalVisible
    {
        get => _isModalVisible;
        private set => this.RaiseAndSetIfChanged(ref _isModalVisible, value);
    }

    private readonly SongSelectViewModel _songSelectViewModel;
    private readonly IServiceProvider _serviceProvider;
    private readonly IModalService _modalService; // Inject Modal Service

    public MainWindowViewModel(SongSelectViewModel songSelectViewModel, IServiceProvider serviceProvider,
        NotificationOverlayViewModel notificationOverlay, IModalService modalService) // Inject ModalService
    {
        _songSelectViewModel = songSelectViewModel;
        _serviceProvider = serviceProvider;
        _modalService = modalService;

        NotificationOverlay = notificationOverlay;
        CurrentPage = _songSelectViewModel;


        // Subscribe to page navigation
        Disposables.Add(_songSelectViewModel.SongSelected.Subscribe(LoadSong));

        // Subscribe to modal service events
        Disposables.Add(_modalService.ShowModalObservable.Subscribe(vm =>
        {
            ModalContent = vm;
            IsModalVisible = true;
        }));

        Disposables.Add(_modalService.CloseModalObservable.Subscribe(_ =>
        {
            ModalContent = null;
            IsModalVisible = false;
        }));

        IsModalVisible = _modalService.IsModalOpen;
        Disposables.Add(_modalService.IsModalOpenChanged.Subscribe(value =>
        {
            IsModalVisible = value;
        }));
    }

    private void LoadSong(Song song)
    {
        var songDetailVM = _serviceProvider.GetRequiredService<SongDetailViewModel>();

        // Subscribe to the back navigation before loading the song
        Disposables.Add(songDetailVM.NavigateBack.Subscribe(_ =>
        {
            CurrentPage = _songSelectViewModel;
        }));

        songDetailVM.LoadSong(song);
        CurrentPage = songDetailVM;
    }
}