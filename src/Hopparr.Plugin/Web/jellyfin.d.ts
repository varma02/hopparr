/** The globals Jellyfin 12's web client offers to plugins; only what Hopparr uses. */
interface JellyfinApiClient {
    getCurrentUserId(): string | null;
    getUrl(path: string, query?: Record<string, string>): string;
    /** Without a dataType it resolves to the response itself. It always rejects with the response itself. */
    fetch<T = Response>(request: { type: 'GET' | 'POST' | 'PUT' | 'PATCH'; url: string; dataType?: 'json'; contentType?: string; data?: string }): Promise<T>;
    serverId(): string;
    getItem(userId: string, itemId: string): Promise<JellyfinItem>;
    getUsers(): Promise<JellyfinUser[]>;
    getPluginConfiguration<T>(pluginId: string): Promise<T>;
    updatePluginConfiguration(pluginId: string, configuration: object): Promise<unknown>;
    getNamedConfiguration<T>(name: string): Promise<T>;
    updateNamedConfiguration(name: string, configuration: object): Promise<unknown>;
}

interface JellyfinUser {
    Id: string;
    Name: string;
    Policy: { IsAdministrator: boolean };
}

interface JellyfinItem {
    Id: string;
    Type: string;
    LocationType?: string;
    ProviderIds: { Tmdb?: string; Tvdb?: string; Imdb?: string };
    /** Only of an episode, like the numbers of its season and its own. */
    SeriesId?: string;
    ParentIndexNumber?: number;
    IndexNumber?: number;
}

declare const ApiClient: JellyfinApiClient;

interface Window {
    /** Not set until the client has connected to its server. */
    ApiClient?: JellyfinApiClient;
}

declare const Dashboard: {
    /** A plain string is shown as a toast. */
    alert(message: string): void;
    showLoadingMsg(): void;
    hideLoadingMsg(): void;
    dialogHelper: {
        createDialog(options: { removeOnClose: boolean; scrollY: boolean }): HTMLElement;
        open(dialog: HTMLElement): Promise<unknown>;
        close(dialog: HTMLElement): void;
    };
};

declare module '*.css' {
    const text: string;
    export default text;
}
