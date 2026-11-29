'use strict';

const repository = document.documentElement.dataset.repository.trim();
const owner = location.hostname.match(/^([a-z0-9](?:[a-z0-9-]{0,37}[a-z0-9])?)\.github\.io$/i)?.[1];
const projectFolder = location.pathname.split('/')[1];
const repositoryName = projectFolder && !/\.html$/i.test(projectFolder) ? projectFolder : owner + '.github.io';
const target = repository || (owner ? owner + '/' + repositoryName : '');

if (/^[a-z0-9](?:[a-z0-9-]{0,37}[a-z0-9])?\/[a-z0-9_.-]{1,100}$/i.test(target) &&
    !target.endsWith('/.') && !target.endsWith('/..')) {
  const base = 'https://github.com/' + target;
  for (const link of document.querySelectorAll('[data-github-path]')) {
    link.href = base + link.dataset.githubPath;
    link.hidden = false;
  }
  for (const hint of document.querySelectorAll('[data-release-hint]')) hint.hidden = true;
}
