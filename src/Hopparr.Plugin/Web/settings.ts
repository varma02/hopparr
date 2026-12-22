import { text } from './texts';

interface Configuration {
    ContainerUrl: string;
    Secret: string;
}

const PLUGIN_ID = '6b1f0c3e-52c4-4a0e-9d0b-7f5f3c1a8e42';

/** Jellyfin calls this with the settings page when it opens. */
export default function (page: HTMLElement) {
    for (const label of page.querySelectorAll<HTMLElement>('[data-text]')) {
        label.textContent = text(label.dataset.text as Parameters<typeof text>[0]);
    }
    const form = page.querySelector('form')!;
    const url = page.querySelector<HTMLInputElement>('#hopparrUrl')!;
    const secret = page.querySelector<HTMLInputElement>('#hopparrSecret')!;
    const testResult = page.querySelector<HTMLElement>('#hopparrTestResult')!;
    const typed = (): Configuration => ({ ContainerUrl: url.value.trim(), Secret: secret.value });

    const isScriptLoaded = document.querySelector('script[src*="Hopparr/main.js"]') !== null;
    page.querySelector('#hopparrScriptMissing')!.classList.toggle('hide', isScriptLoaded);

    void ApiClient.getPluginConfiguration<Configuration>(PLUGIN_ID).then(configuration => {
        url.value = configuration.ContainerUrl;
        secret.value = configuration.Secret;
    });

    form.addEventListener('submit', event => {
        event.preventDefault();
        void ApiClient.updatePluginConfiguration(PLUGIN_ID, typed()).then(Dashboard.processPluginConfigurationUpdateResult);
    });

    page.querySelector('#hopparrTest')!.addEventListener('click', async () => {
        testResult.textContent = '…';
        const result = await ApiClient.fetch<'Connected' | 'WrongSecret' | 'Unreachable'>({
            type: 'POST',
            url: ApiClient.getUrl('Hopparr/Test'),
            dataType: 'json',
            contentType: 'application/json',
            data: JSON.stringify(typed()),
        });
        testResult.textContent = text(result);
    });
}
