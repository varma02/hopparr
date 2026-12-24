import { language } from './texts';

type Query = Record<string, string>;

/** A call of the plugin, in the user's language. */
export const request = (type: 'GET' | 'POST' | 'PUT' | 'PATCH', path: string, body?: object, query?: Query) => ({
    type,
    url: ApiClient.getUrl(`Hopparr/${path}`, { lang: language(), ...query }),
    ...body && { contentType: 'application/json', data: JSON.stringify(body) },
});

const answerTo = <T>(call: ReturnType<typeof request>) => ApiClient.fetch<T>({ ...call, dataType: 'json' });

export const get = <T>(path: string, query?: Query) => answerTo<T>(request('GET', path, undefined, query));
export const post = <T>(path: string, body?: object) => answerTo<T>(request('POST', path, body));
export const put = <T>(path: string, body: object) => answerTo<T>(request('PUT', path, body));
export const patch = <T>(path: string, body: object) => answerTo<T>(request('PATCH', path, body));
