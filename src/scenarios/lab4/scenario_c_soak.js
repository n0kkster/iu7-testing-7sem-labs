import { sleep } from 'k6';
import { getRandomUser, login, executeUserJourney } from './common.js';

const errorRate = __ENV.ERROR_RATE ? parseFloat(__ENV.ERROR_RATE) : 0.0;

export const options = {
    scenarios: {
        soak_test: {
            executor: 'constant-vus',
            vus: 100,
            duration: '10m',
        },
    },
};

export default function () {
    const user = getRandomUser();
    let token = null;

    try {
        token = login(user);
    } catch (e) {
        sleep(1.0);
        return;
    }

    if (!token) {
        sleep(1.0);
        return;
    }

    for (let i = 0; i < 3; i++) {
        executeUserJourney(token, errorRate);
    }
}
