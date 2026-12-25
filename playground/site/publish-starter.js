import {lang} from './hub.js';
import {showPublisher} from './publish.js';

if (lang === 'sl') {
    document.title = 'Začni projekt · ArcticC';
    for (const element of document.querySelectorAll('[data-sl]')) element.textContent = element.dataset.sl;
    document.querySelector('nav [href="./"]:not(.brand)').href = './?lang=sl';
}
showPublisher(document.getElementById('starter-form'), lang);
