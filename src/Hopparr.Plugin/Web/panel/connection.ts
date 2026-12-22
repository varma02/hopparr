import type { Connection } from './texts';

const PLUGIN_ID = '6b1f0c3e-52c4-4a0e-9d0b-7f5f3c1a8e42';

/** The plugin's own configuration, kept by Jellyfin. */
export interface Configuration {
    ContainerUrl: string;
    Secret: string;
}

export const savedConfiguration = () => ApiClient.getPluginConfiguration<Configuration>(PLUGIN_ID);

export const saveConfiguration = (configuration: Configuration) => ApiClient.updatePluginConfiguration(PLUGIN_ID, configuration);

export const testConnection = (configuration: Configuration) => ApiClient.fetch<Connection>({
    type: 'POST',
    url: ApiClient.getUrl('Hopparr/Test'),
    dataType: 'json',
    contentType: 'application/json',
    data: JSON.stringify(configuration),
});
