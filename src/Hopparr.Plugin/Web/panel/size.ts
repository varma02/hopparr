import { language } from '../texts';

const GIB = 2 ** 30;

export const size = (bytes: number) => `${new Intl.NumberFormat(language(), { maximumFractionDigits: 1 }).format(bytes / GIB)} GiB`;
