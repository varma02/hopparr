/** The globals Jellyfin 12's web client offers to plugins; only what Hopparr uses. */
interface JellyfinApiClient {
    getCurrentUserId(): string | null;
    getUrl(path: string, query?: Record<string, string>): string;
    fetch<T>(request: { type: 'GET' | 'POST'; url: string; dataType: 'json'; contentType?: string; data?: string }): Promise<T>;
    getPluginConfiguration<T>(pluginId: string): Promise<T>;
    updatePluginConfiguration(pluginId: string, configuration: object): Promise<unknown>;
}

declare const ApiClient: JellyfinApiClient;

interface Window {
    /** Not set until the client has connected to its server. */
    ApiClient?: JellyfinApiClient;
}

declare const Dashboard: {
    /** A plain string is shown as a toast. */
    alert(message: string): void;
    processPluginConfigurationUpdateResult(): void;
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
